#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using FFXU.Api;
using FFXU.Runtime.Looks.Flora;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using Debug = UnityEngine.Debug;

namespace FFXU.Runtime.Looks.Foliage
{
    /// <summary>
    /// Lane R6: the Remastered look's foliage. When a room is shown, every material is measured once (its cut, its
    /// texture's colour and edge, the shape of its meshes) and <see cref="FoliageRules"/> say which are plants. Each
    /// plant part then draws with a copy of its material on <c>FFXU/Foliage/Map</c> (the classic surface with wind,
    /// an underwater current and leaf shading) and a copy of its mesh that carries each vertex's bend weight. Ground
    /// that the rules call grassy gets generated grass (<see cref="FoliageGrass"/>). Nothing here reads a list of the
    /// game's files: the same rules run in every room.
    /// <para>Pinned Classic (<c>--look=classic</c>, the sweep) never gets here: the room keeps the game's materials
    /// and meshes untouched. A live Classic (F7, lane B67) keeps the room's foliage built and hands the game's own
    /// materials and meshes back (<see cref="Apply"/>(false)); the switch back puts the copies in again.</para>
    /// <para>Lane B83: room set-up is split across frames (~2 ms/frame main-thread budget via
    /// <see cref="FoliageBudgetSplitter"/>) with async GPU texture probes and pure computation on a worker thread.
    /// While set-up runs, the room shows cleanly without foliage; once every layer is ready, all materials, meshes,
    /// and generated flora are revealed together in a single atomic frame.</para>
    /// <para>Lane B141/B279: a room shown under a full cover (the game's black fade, or the loading screen) holds the
    /// game's updates (never its sound) at that covered update until its foliage is revealed (<see cref="FoliageRevealHold"/>,
    /// capped at 2 s), so the picture the cover lifts to already has its plants. The layers fade at twice their old
    /// distances (<see cref="FoliageDistances"/>).</para>
    /// </summary>
    [DefaultExecutionOrder(160)] // after StateView3D (100) and ShadowView (150): prop shadow casters are classified on Classic/Map before materials swap
    public sealed class FoliageRuntime : MonoBehaviour
    {
        public static FoliageRuntime? Instance { get; private set; }

        /// <summary>The setting as it takes effect now: <c>--foliage=off|on|low|high</c>, else the user's, and Off in
        /// the Classic look.</summary>
        public static FoliageQuality Effective(UserSettings settings) =>
            LiveLook.Classic ? FoliageQuality.Off : Forced ?? settings.Foliage;
        /// <summary>
        /// Lane B67: the quality the room is built at. In a run that can switch look, the room's foliage is built for
        /// the Remastered setting whatever the look and only switched on or off (<see cref="Apply"/>), so F7 costs no
        /// set-up; pinned Classic (<c>--look=classic</c>) builds none.
        /// </summary>
        public static FoliageQuality Built(UserSettings settings) =>
            LiveLook.ClassicOnly ? FoliageQuality.Off : Forced ?? settings.Foliage;
        public static readonly FoliageQuality? Forced = Parse(GameSettings.Arg("foliage"));
        public static FoliageQuality? Parse(string? arg) => arg switch
        {
            "off" or "classic" or "false" => FoliageQuality.Off,
            "low" => FoliageQuality.Low,
            "on" or "high" or "true" => FoliageQuality.High,
            _ => null,
        };
        public static string Label(UserSettings settings) =>
            LiveLook.Classic ? "Off (classic look)"
            : Forced is { } f ? f + " (this run)" : settings.Foliage.ToString();

        // Lane R12 (kilika-woods): live-switchable Vines and Path detail settings (--vines=on|off, --path-detail=on|off).
        public static readonly bool? ForcedVines = ParseBool(GameSettings.Arg("vines"));
        public static readonly bool? ForcedPathDetail = ParseBool(GameSettings.Arg("path-detail"));
        public static bool? ParseBool(string? arg) => arg?.ToLowerInvariant() switch
        {
            "on" or "true" or "1" or "remastered" => true,
            "off" or "false" or "0" or "classic" => false,
            _ => null,
        };
        public static bool VinesEffective(UserSettings settings) =>
            !LiveLook.Classic && (ForcedVines ?? (Forced == FoliageQuality.Off ? false : settings.Vines));
        public static bool VinesBuilt(UserSettings settings) =>
            !LiveLook.ClassicOnly && (ForcedVines ?? (Forced == FoliageQuality.Off ? false : settings.Vines));
        public static string VinesLabel(UserSettings settings) =>
            LiveLook.Classic ? "Off (classic look)"
            : ForcedVines is { } f ? (f ? "On" : "Off") + " (this run)" : (settings.Vines ? "On" : "Off");
        public static bool PathDetailEffective(UserSettings settings) =>
            !LiveLook.Classic && (ForcedPathDetail ?? (Forced == FoliageQuality.Off ? false : settings.PathDetail));
        public static bool PathDetailBuilt(UserSettings settings) =>
            !LiveLook.ClassicOnly && (ForcedPathDetail ?? (Forced == FoliageQuality.Off ? false : settings.PathDetail));
        public static string PathDetailLabel(UserSettings settings) =>
            LiveLook.Classic ? "Off (classic look)"
            : ForcedPathDetail is { } f ? (f ? "On" : "Off") + " (this run)" : (settings.PathDetail ? "On" : "Off");

        // ---- what the room has ----------------------------------------------------------------------------------------

        private sealed class Swap
        {
            public Renderer Renderer = null!;
            public Material[] Classic = null!, Active = null!;
            public Material[]? Foliage, WithMoss, PathMats, WithLake;
            public Mesh? ClassicMesh, FoliageMesh;
            public MeshFilter? Filter;
            public SkinnedMeshRenderer? Skin;
            /// <summary>The submeshes drawn as foliage.</summary>
            public readonly List<int> Submeshes = new();
            public bool HasPlants, HasMoss, HasPath, HasLake, IsSky, HasBones;
        }

        // ---- the plants' shadows (lane B401) ---------------------------------------------------------------------------

        /// <summary>Lane B401: how many plant submeshes cast through <see cref="DrawPlantShadows"/> in this room.</summary>
        internal int PlantShadowDraws { get; private set; }

        /// <summary>Lane B401: how many plant submeshes cast with their own (prop-sized) part.</summary>
        internal int PlantShadowParts { get; private set; }

        private RenderParams _shadowParams;
        private MaterialPropertyBlock? _shadowProps;
        private bool _shadowParamsReady;

        /// <summary>Lane B401 review: room-level gate for <see cref="DrawPlantShadows"/>.</summary>
        internal static bool ShouldDrawPlantShadows(bool foliageOn, bool shadowsOn, bool classic, bool fallbackActive, bool legacyPlants) =>
            foliageOn && shadowsOn && !classic && !fallbackActive && !legacyPlants;

        /// <summary>Lane B401 review: true only when a SkinnedMeshRenderer actually carries bone skinning (not morph-target-only map parts).</summary>
        internal static bool HasBoneSkinning(SkinnedMeshRenderer? skin, Mesh? mesh) =>
            skin != null && ((skin.bones != null && skin.bones.Length > 0) || (mesh != null && mesh.bindposeCount > 0));

        /// <summary>Lane B401 review: per-part gate for <see cref="DrawPlantShadows"/> (never sky domes, never bone-skinned parts).</summary>
        internal static bool PartDrawsPlantShadowAlone(bool hasPlants, bool isSky, bool hasBones, ShadowCastingMode mode, bool rendererActive) =>
            hasPlants && !isSky && !hasBones && mode == ShadowCastingMode.Off && rendererActive;

        /// <summary>
        /// Lane B401: a plant whose part is not a prop (the tufts across the Calm Lands are one 260-unit mesh with the
        /// ground's layers) casts nothing through the map's rule, which keeps whole room-sized parts off. Its plant
        /// submeshes alone are drawn into the shadow map here (shadows only, the part's own placement and layer), so the
        /// grass casts while the ground and walls around it don't. Parts that cast already (prop-sized) are left to it.
        /// </summary>
        private void DrawPlantShadows()
        {
            if (!ShouldDrawPlantShadows(_on, Looks.ShadowSettings.On, LiveLook.Classic, Looks.ShadowView.FallbackActive, Looks.ShadowSettings.LegacyPlants)) return;
            if (!_shadowParamsReady)
            {
                _shadowParams = new RenderParams { shadowCastingMode = ShadowCastingMode.ShadowsOnly, receiveShadows = false };
                _shadowProps = new MaterialPropertyBlock();
                _shadowParamsReady = true;
            }
            for (int i = 0; i < _swaps.Count; i++)
            {
                var s = _swaps[i];
                var r = s.Renderer;
                if (s.Foliage == null || s.FoliageMesh == null || r == null) continue;
                bool active = r.enabled && !r.forceRenderingOff && r.gameObject.activeInHierarchy;
                if (!PartDrawsPlantShadowAlone(s.HasPlants, s.IsSky, s.HasBones, r.shadowCastingMode, active)) continue;
                _shadowParams.layer = r.gameObject.layer;
                _shadowParams.renderingLayerMask = r.renderingLayerMask;
                _shadowParams.worldBounds = r.bounds;
                if (r.HasPropertyBlock())
                {
                    r.GetPropertyBlock(_shadowProps!);
                    _shadowParams.matProps = _shadowProps;
                }
                else _shadowParams.matProps = null;
                var l2w = r.transform.localToWorldMatrix;
                for (int k = 0; k < s.Submeshes.Count; k++)
                {
                    int sub = s.Submeshes[k];
                    if (sub >= s.Foliage.Length || sub >= s.FoliageMesh.subMeshCount) continue;
                    var m = s.Foliage[sub];
                    if (m == null || !m.GetShaderPassEnabled("ShadowCaster")) continue;
                    _shadowParams.material = m;
                    Graphics.RenderMesh(_shadowParams, s.FoliageMesh, sub, l2w);
                }
            }
        }

        /// <summary>
        /// Lane B474: whether <see cref="DrawPlantShadows"/> casts submesh <paramref name="submesh"/> of
        /// <paramref name="renderer"/> this frame (its plant card), so the overhead casters
        /// (<see cref="Looks.OverheadCasterView"/>) leave it out instead of casting it twice.
        /// </summary>
        internal bool DrawsPlantShadow(Renderer renderer, int submesh)
        {
            if (!ShouldDrawPlantShadows(_on, Looks.ShadowSettings.On, LiveLook.Classic, Looks.ShadowView.FallbackActive, Looks.ShadowSettings.LegacyPlants)) return false;
            for (int i = 0; i < _swaps.Count; i++)
            {
                var s = _swaps[i];
                if (!ReferenceEquals(s.Renderer, renderer)) continue;
                if (!s.HasPlants || s.IsSky || s.HasBones || s.Foliage == null || s.FoliageMesh == null) return false;
                if (!s.Submeshes.Contains(submesh) || submesh >= s.Foliage.Length || submesh >= s.FoliageMesh.subMeshCount) return false;
                var m = s.Foliage[submesh];
                return m != null && m.GetShaderPassEnabled("ShadowCaster");
            }
            return false;
        }

        private void CountPlantShadows()
        {
            PlantShadowDraws = 0;
            PlantShadowParts = 0;
            bool allowAlone = !Looks.ShadowSettings.LegacyPlants;
            for (int i = 0; i < _swaps.Count; i++)
            {
                var s = _swaps[i];
                if (!s.HasPlants || s.IsSky || s.Foliage == null || s.Renderer == null) continue;
                for (int k = 0; k < s.Submeshes.Count; k++)
                {
                    int sub = s.Submeshes[k];
                    if (sub >= s.Foliage.Length || s.Foliage[sub] == null || !s.Foliage[sub]!.GetShaderPassEnabled("ShadowCaster")) continue;
                    if (s.Renderer.shadowCastingMode == ShadowCastingMode.Off)
                    {
                        if (allowAlone && !s.HasBones) PlantShadowDraws++;
                    }
                    else PlantShadowParts++;
                }
            }
        }

        private readonly Dictionary<Material, (FoliageKind Kind, Material? Look, FoliageMeasures Measures, float MinY, float MaxY)> _materials = new();
        private readonly Dictionary<Material, Material> _mossMaterials = new();
        // lane B548: the game's material -> its Macalania lake copy (FFXU/Flora/LakeMap), for the room on show
        private readonly Dictionary<Material, Material> _lakeMaterials = new();
        private readonly List<string> _waterLog = new();
        private Vector4 _lastLight;
        private readonly List<Swap> _swaps = new();
        private readonly List<FoliageGrass.Ground> _ground = new();
        private readonly List<FoliageRules.PlantIsland> _plantIslands = new();
        private readonly List<Vector3> _treeCanopies = new();
        private FoliageGrass? _grass;
        private FloraDrawPass? _floraPass;
        private FloraMoss? _moss;
        private FloraLake? _lake;
        private FloraPathDetail? _pathDetail;
        private FloraVines? _vines;
        private FloraJointPlants? _jointPlants;
        private FloraGroundCover? _cover;
        private FloraBushes? _bushes;
        private FloraUnderwater? _underwater;
        private FloraDetail? _detail;
        private FloraMacalania? _crystal;
        // Lane B550: the region's few authored hero pieces (Macalania's frozen fall, lake ice, root crystal)
        private FloraHeroes? _heroes;
        private FloraMoonflow? _moonflow;
        private FloraForest? _forest; // lane B549
        private string _room = "";
        private IReadOnlyList<ClassicLibrary.Part>? _partsRef;
        // Lane B427: pre-battle field room foliage kept parked (hidden, not destroyed) while in /btlmap/.
        private bool _parkedForBattle;
        private string _parkedRoom = "";
        private IReadOnlyList<ClassicLibrary.Part>? _parkedPartsRef;
        private int _parkedLookRevision = -1;
        private float? _parkedWaterLevel;
        private Rect _parkedWaterArea;
        private RoomMap.WalkGeometry? _parkedFloor;
        private int _parkedPlants, _parkedPlantTriangles;
        private bool _parkedNaturalRoom;
        private FloraBiome _parkedRoomBiome = FloraBiome.Field;
        private float _parkedRoomCeilingCoverage, _parkedRoomIndoorFactor, _parkedRoomSandGroundShare;
        private bool _parkedRoomHasSky, _parkedRoomDesert, _parkedSeaFloraRefused;
        private int _parkedSandMossRefused;
        private double _parkedJointPlantsComputeMs;
        private string _parkedCensus = "";
        private FoliageWindProfile _parkedAreaWind = FoliageWindTable.Default;
        private FoliageQuality _applied = FoliageQuality.Off;
        private bool _appliedPathBuilt, _appliedVinesBuilt;
        private bool _on, _pathActive, _vinesActive, _shown = true, _pathShown = true, _vinesShown = true, _naturalRoom;
        private bool _waitingForVisibleParts;
        private double _waitVisibleSince;
        private bool[]? _seenVisible;
        private bool[]? _relevantParts;
        private int _hiddenRelevantCount;
        private int _lastVisPollFrame = -100;
        private Shader? _shader;
        private RenderTexture? _probe;
        private Texture2D? _probeRead;

        /// <summary>Lane B100, dev builds: <c>--flora-placement-log</c> logs every plant/ground placement decision.</summary>
        private static readonly bool PlacementLog = BuildFlavor.IsDev && GameSettings.Flag("flora-placement-log");
        /// <summary>Lane B100, dev builds: <c>--flora-legacy-placement</c> restores pre-B100 placement for before/after checks.</summary>
        private static readonly bool LegacyPlacement = BuildFlavor.IsDev && GameSettings.Flag("flora-legacy-placement");
        /// <summary>Lane B126, dev builds: <c>--flora-legacy-joints</c> bypasses the indoor/natural room gate for before/after timing checks.</summary>
        private static readonly bool LegacyJoints = BuildFlavor.IsDev && GameSettings.Flag("flora-legacy-joints");
        /// <summary>
        /// Lane B295, dev builds: <c>--flora-legacy-b295</c> turns off the sand, desert, enclosed-water and camera-view
        /// rules (before/after pictures and cost from one player).
        /// </summary>
        private static readonly bool LegacyB295 = BuildFlavor.IsDev && GameSettings.Flag("flora-legacy-b295");
        private static readonly int ViewFadeOffId = Shader.PropertyToID("_FloraViewFadeOff");
        /// <summary>Lane B179, dev builds: <c>--flora-legacy-visibility</c> disables the visibility wait &amp; reveal rebuild for before/after bug reproduction.</summary>
        private static readonly bool LegacyVisibility = BuildFlavor.IsDev && GameSettings.Flag("flora-legacy-visibility");
        /// <summary>Lane B427, dev builds: <c>--foliage-legacy-battle-rebuild</c> tears down field foliage on entering a battle instead of keeping it parked (for before/after battle cost &amp; pop-in checks).</summary>
        private static readonly bool LegacyBattleRebuild = BuildFlavor.IsDev && GameSettings.Flag("foliage-legacy-battle-rebuild");
        /// <summary>Lane B179, dev builds: <c>--flora-legacy-biome</c> forces Forest biome everywhere for before/after checks.</summary>
        private static readonly bool LegacyBiome = BuildFlavor.IsDev && GameSettings.Flag("flora-legacy-biome");
        /// <summary>Lane B215, dev builds: <c>--foliage-mesh-read=main</c> copies every part's mesh on the main thread, as before the worker did.</summary>
        private static readonly bool MainThreadMeshRead = BuildFlavor.IsDev && GameSettings.Arg("foliage-mesh-read") == "main";
        /// <summary>Lane B215, dev builds: <c>--foliage-verify-mesh-read</c> copies every mesh the old way too and logs whether the worker's differs.</summary>
        private static readonly bool VerifyMeshRead = BuildFlavor.IsDev && GameSettings.Flag("foliage-verify-mesh-read");
        // Lane B215, dev builds (--foliage-gc-watch): a spinning thread measures the collector's stops during a set-up
        private static readonly bool GcWatch = BuildFlavor.IsDev && GameSettings.Flag("foliage-gc-watch");
        /// <summary>Dev builds: the room's log line splits "unattributed" by the frame's phase.</summary>
        private static readonly bool UntimedSplit = BuildFlavor.IsDev;
        /// <summary>
        /// Lane B215: set-ups cancelled while their worker still read mesh snapshots. Unity releases a snapshot only
        /// on the main thread (<see cref="FoliageMeshCopy.Release"/>), so the next <see cref="Tick"/> after each of
        /// those workers has ended releases them (<see cref="ReleasePendingSnapshots"/>).
        /// </summary>
        private static readonly List<RoomSetup> PendingSnapshotRelease = new List<RoomSetup>();

        /// <summary>Whether the current room has active, unparked foliage ready to report and draw.</summary>
        private bool ActiveReady => Ready && !_parkedForBattle;

        /// <summary>Lane B427: true while a pre-battle field room's built foliage is kept parked (hidden) during battle.</summary>
        public bool ParkedForBattle => _parkedForBattle;

        /// <summary>What the rules found in the room shown (the checks and the log).</summary>
        public int Plants { get; private set; }
        /// <summary>Lane B578: the room's plant islands on the still-water sway profile (all rooms, a census line).</summary>
        public int StillWaterIslands { get; private set; }
        public int PlantTriangles { get; private set; }
        public bool IsNaturalRoom => ActiveReady && _naturalRoom;
        public FloraBiome RoomBiome { get; private set; } = FloraBiome.Field;
        public int GroundParts => ActiveReady ? _ground.Count : 0;
        public int Blades => ActiveReady ? (_grass?.Blades ?? 0) : 0;
        public int CoverCount => ActiveReady ? (_cover?.Total ?? 0) : 0;
        public int CoverFerns => ActiveReady ? (_cover?.Ferns ?? 0) : 0;
        public int CoverClovers => ActiveReady ? (_cover?.Clovers ?? 0) : 0;
        public int CoverTallTufts => ActiveReady ? (_cover?.TallTufts ?? 0) : 0;
        /// <summary>Lane B404: the region set's pieces (Macalania: crystal undergrowth, sprays, flowers, shards, motes).</summary>
        public int CrystalCount => ActiveReady ? (_crystal?.Total ?? 0) : 0;
        public int CrystalCountOf(int kind) => ActiveReady ? (_crystal?.CountOf(kind) ?? 0) : 0;
        /// <summary>Lane B550: hero pieces placed in the room, their triangles, and the names (comma-separated).</summary>
        public int HeroCount => ActiveReady ? (_heroes?.Count ?? 0) : 0;
        public int HeroTriangles => ActiveReady ? (_heroes?.Triangles ?? 0) : 0;
        public string HeroNames => ActiveReady ? (_heroes?.Names ?? "") : "";
        /// <summary>Lane B578: the Moonflow's copies of its own plants, and their triangles.</summary>
        public int MoonflowCopies => ActiveReady ? (_moonflow?.Copies ?? 0) : 0;
        public int MoonflowTriangles => ActiveReady ? (_moonflow?.Triangles ?? 0) : 0;
        public int ForestPlants => ActiveReady ? (_forest?.Plants ?? 0) : 0;
        public int ForestLights => ActiveReady ? (_forest?.Lights ?? 0) : 0;
        public int ForestWoodMats => ActiveReady ? (_forest?.WoodMats ?? 0) : 0;
        public int MossMaterials => ActiveReady ? (_moss?.MaterialCount ?? 0) : 0;
        /// <summary>Lane B548: the room's lake materials (Macalania's frozen lake: deep ice, snow, wind), 0 elsewhere.</summary>
        public int LakeMaterials => ActiveReady ? (_lake?.MaterialCount ?? 0) : 0;
        public int PathMaterials => ActiveReady ? (_pathDetail?.MaterialCount ?? 0) : 0;
        public int PavedStoneMaterials => ActiveReady ? (_pathDetail?.PavedStoneCount ?? 0) : 0;
        public int OvergrownPathMaterials => ActiveReady ? (_pathDetail?.OvergrownPathCount ?? 0) : 0;
        public int PathUniqueBaked => ActiveReady ? (_pathDetail?.UniqueBakedCount ?? 0) : 0;
        public float PathMeanReliefScale => ActiveReady ? (_pathDetail?.MeanNormalScale ?? 0f) : 0f;
        public float PathMaxReliefScale => ActiveReady ? (_pathDetail?.MaxNormalScale ?? 0f) : 0f;
        public float RoomCeilingCoverage { get; private set; }
        public float RoomIndoorFactor { get; private set; }
        public bool RoomHasSky { get; private set; }
        /// <summary>Lane B295: the room is a desert (sand floor, no grassy ground): never natural, no generated land flora.</summary>
        public bool RoomDesert { get; private set; }
        /// <summary>Lane B295: the share of the room's level opaque ground that is sand.</summary>
        public float RoomSandGroundShare { get; private set; }
        /// <summary>Lane B295: sand materials kept from moss in this room.</summary>
        public int SandMossRefused { get; private set; }
        /// <summary>Lane B295: the room's water is enclosed and built (no sky or roofed), so no seabed plants grew.</summary>
        public bool SeaFloraRefused { get; private set; }
        public double PathBakeMs => ActiveReady ? (_pathDetail?.BakeMs ?? 0) : 0;
        public int VineCount => ActiveReady ? (_vines?.Total ?? 0) : 0;
        public int HangingVineCount => ActiveReady ? (_vines?.HangingCount ?? 0) : 0;
        public int CatenaryVineCount => ActiveReady ? (_vines?.CatenaryCount ?? 0) : 0;
        public int ClimbingVineCount => ActiveReady ? (_vines?.ClimbingCount ?? 0) : 0;
        public int VineTriangles => ActiveReady ? (_vines?.Triangles ?? 0) : 0;
        public double VinesBuildMs => ActiveReady ? (_vines?.BuildMs ?? 0) : 0;
        public int JointPlantCount => ActiveReady ? (_jointPlants?.Total ?? 0) : 0;
        public int JointTuftCount => ActiveReady ? (_jointPlants?.TuftCount ?? 0) : 0;
        public int JointMossCount => ActiveReady ? (_jointPlants?.MossCount ?? 0) : 0;
        public int JointFernCount => ActiveReady ? (_jointPlants?.FernCount ?? 0) : 0;
        public double JointPlantsBuildMs => ActiveReady ? (_jointPlants?.BuildMs ?? 0) : 0;
        public double JointPlantsComputeMs { get; private set; }
        public int BushCount => ActiveReady ? (_bushes?.Total ?? 0) : 0;
        public int BushFerns => ActiveReady ? (_bushes?.FernCount ?? 0) : 0;
        public int BushGrassClumps => ActiveReady ? (_bushes?.GrassClumpCount ?? 0) : 0;
        public int UnderwaterCount => ActiveReady ? (_underwater?.Total ?? 0) : 0;
        public int DetailCount => ActiveReady ? (_detail?.Total ?? 0) : 0;
        public int DetailFlowers => ActiveReady ? (_detail?.Flowers ?? 0) : 0;
        public int DetailSeedHeads => ActiveReady ? (_detail?.SeedHeads ?? 0) : 0;
        public int TotalFerns => CoverFerns + BushFerns + JointFernCount;
        public int VisibilityRebuilds { get; private set; }
        public int FloraPassFrames => _floraPass?.PassFrames ?? 0;
        public string Census { get; private set; } = "";
        /// <summary>Whether the current room's foliage set-up has finished and been revealed.</summary>
        public bool Ready { get; private set; } = true;
        /// <summary>Total main-thread time spent setting the room up, ms.</summary>
        public double SetupMs { get; private set; }
        /// <summary>Worst single main-thread frame during the room's foliage set-up, ms.</summary>
        public double MaxSetupFrameMs { get; private set; }
        /// <summary>Number of Unity frames the room's foliage set-up spanned.</summary>
        public int SetupFrames { get; private set; }
        /// <summary>Wall time from room change until foliage became visible, ms.</summary>
        public double ArrivalMs { get; private set; }
        /// <summary>Lane B141/B279: the current room's foliage holds the game's updates (never sound) under its cover until it is revealed.</summary>
        public bool RevealHolding => _revealHold.Holding;
        /// <summary>Lane B141: how long the last reveal hold kept the game, ms (0 when none held).</summary>
        public double LastRevealHoldMs => _revealHold.LastHoldMs;
        /// <summary>Lane B141: Unity frames the current room was drawn before its foliage was revealed (0: the reveal
        /// came on or before the room's first visible frame; counted only while the screen was not covered).</summary>
        public int UncoveredFramesBeforeReveal { get; private set; }

        // ---- the clock and the wind ------------------------------------------------------------------------------------

        private double _clock;
        /// <summary>Lane B462: the Unity frame the clock was last advanced (it stands while the flora is hidden).</summary>
        private int _clockFrame = -1;

        /// <summary>
        /// Lane B462: the flora's clock (seconds of game time at the wind's speed, wrapped at 1024), for what moves in
        /// the same water or wind as the plants (KO bodies afloat). <paramref name="fallback"/> (game seconds) when the
        /// flora's clock did not run this frame or the last: no flora here, or none shown.
        /// </summary>
        public static double CurrentClock(double fallback) =>
            Instance is { } f && f._clockFrame >= Time.frameCount - 1 ? f._clock : fallback % 1024.0;

        /// <summary>Lane grass-cull: a check holds the wind at this clock (seconds), so two runs' pictures compare.</summary>
        internal double? HeldClock;

        private long _lastUpdate = -1;
        private float _lastAlpha;
        private static readonly int WindId = Shader.PropertyToID("_FoliageWind"), WindCalmId = Shader.PropertyToID("_FoliageWindCalm"),
            WaterId = Shader.PropertyToID("_FoliageWater"),
            LightId = Shader.PropertyToID("_FoliageLight"), LookId = Shader.PropertyToID("_FoliageLook"),
            WaterAreaId = Shader.PropertyToID("_FoliageWaterArea");
        /// <summary>The wind's direction (degrees from +x towards +z), strength 0..1, flutter 0..1, and drift speed. A check may set them.</summary>
        public float WindAngle = 35, WindStrength = .55f, WindFlutter = 1f, WindSpeed = 1f;
        /// <summary>The room's area wind profile from <see cref="FoliageWindTable"/>.</summary>
        public FoliageWindProfile AreaWind { get; private set; } = FoliageWindTable.Default;
        /// <summary>The room's water surface height (world units), when the room has a water surface.</summary>
        public float? WaterLevel { get; private set; }
        /// <summary>The water surface's extent over the ground (world x, z): only plants under it are under water.</summary>
        public Rect WaterArea { get; private set; }
        /// <summary>The room's floor (the walk mesh), once read; the grass and the check's views keep to it.</summary>
        internal RoomMap.WalkGeometry? Floor { get; private set; }

        /// <summary>Whether a point is under the room's water: below its surface and within its extent.</summary>
        internal bool UnderWater(Vector3 at, float depth = 3) =>
            WaterLevel is { } w && at.y < w - depth && WaterArea.Contains(new Vector2(at.x, at.z));

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameHost.Instance == null || Instance != null) return;
            var go = new GameObject("FFXU foliage");
            DontDestroyOnLoad(go);
            go.AddComponent<FoliageRuntime>();
        }

        private void Awake()
        {
            Instance = this;
            _shader = Resources.Load<Shader>("FoliageMap");
            if (!LiveLook.ClassicOnly)
            {
                FloraTextures.StartPrebuild();
                // Pre-create procedural flora layers & shaders once at startup so a room change never pays
                // first-use Resources.Load<Shader> or procedural mesh creation stalls (lane B83).
                _floraPass = new FloraDrawPass();
                _moss = new FloraMoss();
                _lake = new FloraLake();
                _pathDetail = new FloraPathDetail();
                _vines = new FloraVines();
                _jointPlants = new FloraJointPlants();
                _grass = new FoliageGrass();
                _cover = new FloraGroundCover();
                _bushes = new FloraBushes();
                _underwater = new FloraUnderwater();
                _detail = new FloraDetail();
                _crystal = new FloraMacalania();
                _heroes = new FloraHeroes();
                _moonflow = new FloraMoonflow();
                _forest = new FloraForest();
            }
            if (FoliageSelfTest.Wanted) gameObject.AddComponent<FoliageSelfTest>();
        }

        private void OnDisable() => ClearRevealHold();

        private void ClearRevealHold()
        {
            ReleaseRevealHold(_revealHold.ForceRelease(Time.realtimeSinceStartupAsDouble));
            _holdBlack = false;
            _pendingRoom = "";
            _pendingCovered = false;
            _waitHeldBlack = false;
            _waitHeldBlackRoom = "";
            Effects.ScreenFilterView.HoldBlack = false;
        }

        private void OnDestroy()
        {
            ClearRevealHold();
            CancelSetup();
            Restore();
            _grass?.Dispose();
            _floraPass?.Dispose();
            _moss?.Dispose();
            _lake?.Dispose();
            _pathDetail?.Dispose();
            _vines?.Dispose();
            _jointPlants?.Dispose();
            _cover?.Dispose();
            _bushes?.Dispose();
            _underwater?.Dispose();
            _detail?.Dispose();
            _crystal?.Dispose();
            _heroes?.Dispose();
            _moonflow?.Dispose();
            _forest?.Dispose();
            FloraTextures.Dispose();
            foreach (var m in _materials.Values) if (m.Look != null) Destroy(m.Look);
            _materials.Clear();
            _mossMaterials.Clear();
            _lakeMaterials.Clear();
            if (_probe != null) { _probe.Release(); Destroy(_probe); }
            if (_probeRead != null) Destroy(_probeRead);
            if (Instance == this) Instance = null;
        }

        /// <summary>Lane B129: incremented whenever <see cref="Apply(bool, bool, bool)"/> swaps room renderer materials (F7, Foliage Quality, Path detail, or async room reveal).</summary>
        public static int MaterialRevision { get; private set; }

        /// <summary>The quality the run asks for now (a check may override it).</summary>
        public FoliageQuality? Override;
        /// <summary>Runtime overrides for Vines and Path detail (used by self-checks for before/after pictures &amp; cost).</summary>
        public bool? VinesOverride;
        public bool? PathDetailOverride;

        private void LateUpdate()
        {
            var host = GameHost.Instance;
            var world = StateView3D.Instance;
            var settings = UserSettings.Current;
            var quality = Override ?? Built(settings);
            bool pathBuilt = PathDetailOverride ?? PathDetailBuilt(settings);
            bool vinesBuilt = VinesOverride ?? VinesBuilt(settings);
            string room = world != null ? world.MapLevel : "";
            var parts = world != null ? world.MapParts : null;
            // lane B67: shown or handed back with the look (and the setting's Off), never rebuilt for it
            bool show = Override != null || Effective(settings) != FoliageQuality.Off;
            bool showPath = PathDetailOverride ?? PathDetailEffective(settings);
            bool showVines = VinesOverride ?? VinesEffective(settings);
            bool anyLayerWanted = quality != FoliageQuality.Off || pathBuilt || vinesBuilt;
            bool buildConfigMatches = quality == _applied && (!pathBuilt || _appliedPathBuilt) && (!vinesBuilt || _appliedVinesBuilt);
            bool gameRunning = host != null && host.Game is { IsRunning: true };
            bool loadAsked = Saves.LoadCover.Rule.Asked;
            bool loadActive = Saves.LoadCover.Rule.Active;
            var snapNow = host?.View.Current;
            bool mapLoading = snapNow != null && (snapNow.World.MapChange || snapNow.World.MapLoading || snapNow.World.SceneLoading);
            bool deferBuildForLoad = FoliageBattlePark.ShouldDeferBuildForLoad(loadAsked, loadActive, mapLoading);

            // Lane B427: while field foliage is kept parked across a battle, resume it on frame 0 when the pre-battle
            // room returns, keep it dormant while the battle runs, or evict it if the parked map, look, load/quit, or settings changed.
            if (_parkedForBattle)
            {
                var parkAction = FoliageBattlePark.StepParked(
                    _parkedRoom,
                    room,
                    ReferenceEquals(parts, _parkedPartsRef),
                    world?.ParkedMapLevel,
                    world != null && ReferenceEquals(world.ParkedMapParts, _parkedPartsRef),
                    buildConfigMatches,
                    lookMatches: LiveLook.Revision == _parkedLookRevision,
                    gameRunning: gameRunning,
                    loadOrTitleActive: loadActive,
                    anyLayerWanted: anyLayerWanted);
                if (parkAction == FoliageParkAction.Resume)
                {
                    ResumeFromBattle(show, showPath, showVines);
                }
                else if (parkAction == FoliageParkAction.StayParked)
                {
                    _room = room;
                    _partsRef = parts;
                    _shown = show;
                    _pathShown = showPath;
                    _vinesShown = showVines;
                }
                else
                {
                    // Evict parked foliage cleanly, then fall through to normal handling for the current room.
                    TeardownRoom();
                    _room = "";
                    _partsRef = null;
                }
            }

            if (!_parkedForBattle)
            {
                bool partsChangedNow = !LegacyVisibility && !ReferenceEquals(parts, _partsRef);
                if (room != _room || partsChangedNow || !buildConfigMatches)
                {
                    bool hasBuiltLayer = _applied != FoliageQuality.Off || _appliedPathBuilt || _appliedVinesBuilt;
                    if (FoliageBattlePark.ShouldPark(
                        LegacyBattleRebuild,
                        _room,
                        Ready,
                        hasBuiltLayer,
                        _setup != null,
                        _waitingForVisibleParts,
                        room,
                        world?.ParkedMapLevel,
                        world != null && ReferenceEquals(world.ParkedMapParts, _partsRef),
                        buildConfigMatches && anyLayerWanted && gameRunning && !loadActive))
                    {
                        ParkForBattle(room, parts, show, showPath, showVines);
                    }
                    else
                    {
                        // a new room (or reloaded map instance): its parts are new objects; the old room's copies go with it
                        bool resetHold = FoliageBattlePark.ShouldResetRevealHoldOnBuild(_room, _revealHold.Room, room);
                        TeardownRoom();
                        if (resetHold) _revealHold.Reset();
                        if (deferBuildForLoad)
                        {
                            _room = "";
                            _partsRef = null;
                            _applied = quality;
                            _appliedPathBuilt = pathBuilt;
                            _appliedVinesBuilt = vinesBuilt;
                            _shown = show;
                            _pathShown = showPath;
                            _vinesShown = showVines;
                            _waitingForVisibleParts = false;
                            _seenVisible = null;
                            _relevantParts = null;
                            _hiddenRelevantCount = 0;
                            VisibilityRebuilds = 0;
                            Ready = true;
                        }
                        else
                        {
                            _room = room;
                            _partsRef = parts;
                            _applied = quality;
                            _appliedPathBuilt = pathBuilt;
                            _appliedVinesBuilt = vinesBuilt;
                            _shown = show;
                            _pathShown = showPath;
                            _vinesShown = showVines;
                            _waitingForVisibleParts = false;
                            _seenVisible = null;
                            _relevantParts = null;
                            _hiddenRelevantCount = 0;
                            VisibilityRebuilds = 0;
                            if (anyLayerWanted && world != null && room.StartsWith("/map/", StringComparison.Ordinal))
                            {
                                if (!LegacyVisibility && ShouldDeferForVisibility(host, world, 0.0))
                                {
                                    _waitingForVisibleParts = true;
                                    _waitVisibleSince = Time.realtimeSinceStartupAsDouble;
                                    Ready = false;
                                }
                                else
                                {
                                    BeginRoom(world, null);
                                }
                            }
                            else
                            {
                                Ready = true;
                            }
                        }
                    }
                }
                else if (_waitingForVisibleParts && world != null)
                {
                    if (deferBuildForLoad)
                    {
                        _waitingForVisibleParts = false;
                        _room = "";
                        _partsRef = null;
                        Ready = true;
                    }
                    else
                    {
                        _shown = show;
                        _pathShown = showPath;
                        _vinesShown = showVines;
                        double waited = Time.realtimeSinceStartupAsDouble - _waitVisibleSince;
                        if (!ShouldDeferForVisibility(host, world, waited))
                        {
                            _waitingForVisibleParts = false;
                            BeginRoom(world, null);
                        }
                    }
                }
                else if (show != _shown || showPath != _pathShown || showVines != _vinesShown)
                {
                    _shown = show;
                    _pathShown = showPath;
                    _vinesShown = showVines;
                    if (Ready) Apply(show, showPath, showVines);
                }
                else if (!LegacyVisibility && Ready && _setup == null && _hiddenRelevantCount > 0 && world != null
                    && Time.frameCount - _lastVisPollFrame >= 2)
                {
                    _lastVisPollFrame = Time.frameCount;
                    CheckNewlyVisibleParts(host, world, show, showPath, showVines);
                }
            }
            Tick(host);
            TickRevealHold(host, world, room, show || showPath || showVines, deferBuildForLoad);
        }

        private void ParkForBattle(string battleRoom, IReadOnlyList<ClassicLibrary.Part>? battleParts, bool show, bool showPath, bool showVines)
        {
            // Hand Classic materials & meshes back to the parked map so ShadowView/others see a clean map on unpark;
            // all foliage copies, meshes, RTs, and GPU buffers stay alive (zero draws while parked).
            Apply(false, false, false);
            _moss?.UpdateGlobals(false, _applied);
            _lake?.UpdateGlobals(false, _applied, false);
            _pathDetail?.UpdateGlobals(false);
            _parkedRoom = _room;
            _parkedPartsRef = _partsRef;
            _parkedLookRevision = LiveLook.Revision;
            _parkedWaterLevel = WaterLevel;
            _parkedWaterArea = WaterArea;
            _parkedFloor = Floor;
            _parkedPlants = Plants;
            _parkedPlantTriangles = PlantTriangles;
            _parkedNaturalRoom = _naturalRoom;
            _parkedRoomBiome = RoomBiome;
            _parkedRoomCeilingCoverage = RoomCeilingCoverage;
            _parkedRoomIndoorFactor = RoomIndoorFactor;
            _parkedRoomHasSky = RoomHasSky;
            _parkedRoomDesert = RoomDesert;
            _parkedRoomSandGroundShare = RoomSandGroundShare;
            _parkedSandMossRefused = SandMossRefused;
            _parkedSeaFloraRefused = SeaFloraRefused;
            _parkedJointPlantsComputeMs = JointPlantsComputeMs;
            _parkedCensus = Census;
            _parkedAreaWind = AreaWind;
            WaterLevel = null;
            WaterArea = default;
            Floor = null;
            Plants = PlantTriangles = 0;
            PlantShadowDraws = PlantShadowParts = 0;
            RoomBiome = FloraBiome.Field;
            RoomCeilingCoverage = 0f;
            RoomIndoorFactor = 0f;
            RoomHasSky = false;
            RoomDesert = false;
            RoomSandGroundShare = 0f;
            SandMossRefused = 0;
            SeaFloraRefused = false;
            JointPlantsComputeMs = 0;
            Census = "";
            _parkedForBattle = true;
            _room = battleRoom;
            _partsRef = battleParts;
            _shown = show;
            _pathShown = showPath;
            _vinesShown = showVines;
            Ready = true;
            Debug.Log($"ffx foliage: parked {_parkedRoom} foliage for battle {battleRoom} ({_parkedPlants} plant part(s), {_grass?.Blades ?? 0} blade(s), {_cover?.Total ?? 0} cover, {_crystal?.Total ?? 0} crystal, {_moss?.MaterialCount ?? 0} moss mat(s))");
        }

        private void ResumeFromBattle(bool show, bool showPath, bool showVines)
        {
            _parkedForBattle = false;
            _room = _parkedRoom;
            _partsRef = _parkedPartsRef;
            _parkedRoom = "";
            _parkedPartsRef = null;
            _parkedLookRevision = -1;
            WaterLevel = _parkedWaterLevel; _parkedWaterLevel = null;
            WaterArea = _parkedWaterArea; _parkedWaterArea = default;
            Floor = _parkedFloor; _parkedFloor = null;
            Plants = _parkedPlants; _parkedPlants = 0;
            PlantTriangles = _parkedPlantTriangles; _parkedPlantTriangles = 0;
            _naturalRoom = _parkedNaturalRoom; _parkedNaturalRoom = false;
            RoomBiome = _parkedRoomBiome; _parkedRoomBiome = FloraBiome.Field;
            RoomCeilingCoverage = _parkedRoomCeilingCoverage; _parkedRoomCeilingCoverage = 0f;
            RoomIndoorFactor = _parkedRoomIndoorFactor; _parkedRoomIndoorFactor = 0f;
            RoomHasSky = _parkedRoomHasSky; _parkedRoomHasSky = false;
            RoomDesert = _parkedRoomDesert; _parkedRoomDesert = false;
            RoomSandGroundShare = _parkedRoomSandGroundShare; _parkedRoomSandGroundShare = 0f;
            SandMossRefused = _parkedSandMossRefused; _parkedSandMossRefused = 0;
            SeaFloraRefused = _parkedSeaFloraRefused; _parkedSeaFloraRefused = false;
            JointPlantsComputeMs = _parkedJointPlantsComputeMs; _parkedJointPlantsComputeMs = 0;
            Census = _parkedCensus; _parkedCensus = "";
            AreaWind = _parkedAreaWind;
            WindAngle = AreaWind.Angle;
            WindStrength = AreaWind.Strength;
            WindFlutter = AreaWind.Flutter;
            WindSpeed = AreaWind.Speed;
            _shown = show;
            _pathShown = showPath;
            _vinesShown = showVines;
            Ready = true;
            UncoveredFramesBeforeReveal = 0;
            SetupMs = MaxSetupFrameMs = ArrivalMs = 0;
            SetupFrames = 0;
            _lastVisPollFrame = Time.frameCount;
            if (show || showPath || showVines) Apply(show, showPath, showVines);
            else { _on = false; _pathActive = false; _vinesActive = false; }
            CountPlantShadows();
            Debug.Log($"ffx foliage: {_room}: resumed kept foliage after battle ({Plants} plant part(s), {Blades} blade(s), {CoverCount} cover, {MossMaterials} moss mat(s), {JointPlantCount} joints, {VineCount} vines)");
        }

        private bool ShouldDeferForVisibility(GameHost? host, StateView3D world, double waitedSeconds)
        {
            var parts = world.MapParts;
            if (parts.Count == 0) return false;
            var sky = world.SkyRenderers;
            int totalNonSky = 0, visibleNonSky = 0;
            for (int i = 0; i < parts.Count; i++)
            {
                var r = parts[i].Renderer;
                if (r == null || parts[i].Mesh == null || !parts[i].Mesh.isReadable) continue;
                bool isSky = false;
                for (int s = 0; s < sky.Count; s++) if (sky[s] == r) { isSky = true; break; }
                if (isSky) continue;
                totalNonSky++;
                if (r.enabled && r.gameObject.activeInHierarchy) visibleNonSky++;
            }
            if (FloraVisibilityGate.ShouldWaitForVisibleParts(totalNonSky, visibleNonSky, waitedSeconds))
                return true;
            var snap = host?.View.Current;
            bool waitBlack = _waitHeldBlack && world.MapLevel == _waitHeldBlackRoom;
            bool covered = waitBlack || (_pendingCovered && world.MapLevel == _pendingRoom) || ScreenCovered(snap) || BlackFadeDrawn(snap);
            return FloraVisibilityGate.ShouldSettlePartialVisibility(totalNonSky, visibleNonSky, covered, waitedSeconds);
        }

        private void CheckNewlyVisibleParts(GameHost? host, StateView3D world, bool show, bool showPath, bool showVines)
        {
            if (_seenVisible == null || _relevantParts == null) return;
            var parts = world.MapParts;
            int n = Math.Min(parts.Count, _seenVisible.Length);
            if (n == 0) return;
            // Zero-allocation fast path: only allocate and merge if at least one hidden relevant part turned on.
            bool anyNewlyVisible = false;
            for (int i = 0; i < n; i++)
            {
                if (!_relevantParts[i] || _seenVisible[i]) continue;
                var r = parts[i].Renderer;
                if (r != null && r.enabled && r.gameObject.activeInHierarchy) { anyNewlyVisible = true; break; }
            }
            if (!anyNewlyVisible) return;
            var current = new bool[n];
            for (int i = 0; i < n; i++)
            {
                var r = parts[i].Renderer;
                current[i] = r != null && r.enabled && r.gameObject.activeInHierarchy;
            }
            int newlyVisible = FloraVisibilityGate.MergeNewlyVisibleRelevant(_seenVisible, current, _relevantParts);
            if (newlyVisible <= 0) return;
            var seenSnapshot = _seenVisible;
            VisibilityRebuilds++;
            Debug.Log($"ffx foliage: {_room}: {newlyVisible} previously hidden part(s) became visible; rebuilding flora");
            TeardownRoom();
            var snap = host?.View.Current;
            if (ScreenCovered(snap) || BlackFadeDrawn(snap)) _revealHold.Reset();
            _shown = show;
            _pathShown = showPath;
            _vinesShown = showVines;
            _seenVisible = seenSnapshot;
            BeginRoom(world, seenSnapshot);
        }

        // ---- lane B141: the room's first visible picture has its foliage ------------------------------------------------

        // ---- lane B141: the fade distances, live ---------------------------------------------------------------------------

        private float _distanceScale = FoliageDistances.ParseScale(GameSettings.Arg("foliage-distance-scale"));
        private bool _distHigh = true, _distFull = true;

        /// <summary>
        /// Lane B141: the layers' fade distances as a multiple of the pre-B141 ones (<see cref="FoliageDistances.Scale"/>,
        /// 2, by default; <c>--foliage-distance-scale=F</c> for a run). Setting it re-applies every built layer's distance at
        /// once (a shader constant: no rebuild), which the self-test's before/after uses.
        /// </summary>
        public float DistanceScale
        {
            get => _distanceScale;
            set
            {
                _distanceScale = FoliageDistances.ClampScale(value);
                if (_grass != null) _grass.MaxDistance = FoliageDistances.Grass(_distHigh, _distanceScale);
                if (_cover != null) _cover.MaxDistance = FoliageDistances.GroundCover(_distHigh, _distanceScale);
                if (_bushes != null) _bushes.MaxDistance = FoliageDistances.Bushes(_distHigh, _distanceScale);
                if (_underwater != null) _underwater.MaxDistance = FoliageDistances.Underwater(_distHigh, _distanceScale);
                if (_detail != null) _detail.MaxDistance = FoliageDistances.Detail(_distanceScale);
                if (_crystal != null) _crystal.MaxDistance = FoliageDistances.RegionSet(_distHigh, _distanceScale);
                if (_vines != null) _vines.MaxDistance = FoliageDistances.Vines(_distFull, _distanceScale);
                if (_jointPlants != null) _jointPlants.MaxDistance = FoliageDistances.JointPlants(_distFull, _distanceScale);
            }
        }

        private readonly FoliageRevealHold _revealHold = new FoliageRevealHold();
        /// <summary>Lane B141: the set-up's per-frame main-thread budget while the room is held under its cover, ms.</summary>
        internal const double CoveredBudgetMs = 6.0;
        private readonly PauseHolds.Owner _revealPauseOwner = new PauseHolds.Owner("foliage reveal");
        private GameHost? _revealHost;
        private string _uncoveredRoom = "";
        /// <summary><c>--no-foliage-hold</c>: show a room without waiting for its foliage (the pop-in check's before run).</summary>
        private static readonly bool NoRevealHold = GameSettings.Flag("no-foliage-hold") || GameSettings.Flag("no-hold");

        /// <summary>
        /// The screen hides the world this frame: the game's own room fade (<c>Sg_FadeOut</c>/<c>Sg_FadeIn</c>, the
        /// screen filter's fade slot, modes 2-5: <see cref="FadeFilterAlpha"/>) at full strength, the effects' screen fade
        /// or black cover, or the loading screen.
        /// </summary>
        internal static bool ScreenCovered(Snapshot? s)
        {
            float fade = FadeFilterAlpha(s);
            if (Effects.EffectsRuntime.Instance is { } fx)
                fade = Mathf.Max(fade, ScreenFadeCoverAlpha(fx.Fade.OverlayBlackAlpha, fx.Fade.Visible, fx.Fade.Blend, fx.Fade.Colour.a));
            return FoliageRevealHold.Covered(fade, Setup.LoadingScreen.Instance is { FullyShown: true });
        }

        /// <summary>Cover strength from <c>ScreenFadeView</c>: PassUi2d black cover or an opaque Mix fade (never additive/subtractive flashes).</summary>
        internal static float ScreenFadeCoverAlpha(float overlayBlackAlpha, bool fadeVisible, int fadeBlend, float fadeAlpha) =>
            Mathf.Max(overlayBlackAlpha, fadeVisible && fadeBlend == 0 ? fadeAlpha : 0f);

        /// <summary>The cover is black (a fade from/to black, the effects' black, or the loading screen), not a white-out.</summary>
        internal static bool CoverIsBlack(Snapshot? s)
        {
            if (Setup.LoadingScreen.Instance is { FullyShown: true }) return true;
            if (Effects.EffectsRuntime.Instance is { } fx && fx.Fade.OverlayBlackAlpha >= FoliageRevealHold.CoveredAlpha) return true;
            if (s?.Effects?.Filters is not { } filters) return false;
            for (int i = 0; i < filters.Count; i++)
            {
                var f = filters[i];
                if (f.Drawn && (f.Mode == 2 || f.Mode == 3) && f.Alpha >= FoliageRevealHold.CoveredAlpha) return true;
            }
            return false;
        }

        /// <summary>The game's fade-in from black (mode 2) is drawn this update, at any strength.</summary>
        internal static bool BlackFadeDrawn(Snapshot? s)
        {
            if (s?.Effects?.Filters is not { } filters) return false;
            for (int i = 0; i < filters.Count; i++)
            {
                var f = filters[i];
                if (f.Drawn && f.Mode == 2 && f.Alpha > .02f) return true;
            }
            return false;
        }

        /// <summary>The alpha the game's fade filter drew in the update shown (modes 2-5: from/to black or white; 0 if none).</summary>
        internal static float FadeFilterAlpha(Snapshot? s)
        {
            float alpha = 0f;
            if (s?.Effects?.Filters is not { } filters) return 0f;
            for (int i = 0; i < filters.Count; i++)
            {
                var f = filters[i];
                if (f.Drawn && f.Mode >= 2 && f.Mode <= 5) alpha = Mathf.Max(alpha, Mathf.Clamp01(f.Alpha));
            }
            return alpha;
        }

        /// <summary>
        /// Most a room the game entered under its black may keep the black drawn while FFXU has not shown it yet
        /// (StateView3D waits for its map or characters), seconds. Past it the game's own fade shows as before.
        /// </summary>
        internal const double PendingBlackLimitSeconds = 3.0;

        /// <summary>Whether a room's reveal hold may run: live Classic (F7) and Foliage Off never hold.</summary>
        internal static bool HoldAllowed(bool running, bool foliageShown, string shownRoom, string room, string? gameRoom) =>
            running && foliageShown && shownRoom == room && gameRoom == room;

        private void TickRevealHold(GameHost? host, StateView3D? world, string room, bool foliageShown, bool deferBuildForLoad = false)
        {
            double now = Time.realtimeSinceStartupAsDouble;
            var snapshot = host?.View.Current;
            // Lane B427 review: while a save load or Quit-to-Start-Screen is abandoning a battle/room under LoadCover,
            // do not lock in _revealHold for the transient room being left behind.
            if (deferBuildForLoad)
            {
                if (_revealHold.Holding) ReleaseRevealHold(_revealHold.ForceRelease(now));
                _waitHeldBlack = false;
                _waitHeldBlackRoom = "";
                Effects.ScreenFilterView.HoldBlack = false;
                return;
            }
            // Lane B179: while waiting for a transiently hidden room (e.g. battle return with m.Drawn == false) to
            // expose its first visible map part, do not pause-lock the game and do not finalize _revealHold for this
            // room yet; keep black cover if the screen is already covered so there is still zero pop-in.
            if (_waitingForVisibleParts)
            {
                if (_revealHold.Holding) ReleaseRevealHold(_revealHold.ForceRelease(now));
                bool waitPendingBlack = _pendingCovered && room == _pendingRoom;
                bool alreadyHeldBlack = FoliageBattlePark.ShouldContinueWaitBlackCover(_waitHeldBlack, _waitHeldBlackRoom, room, foliageShown);
                bool waitCovered = alreadyHeldBlack || waitPendingBlack || ScreenCovered(snapshot) || BlackFadeDrawn(snapshot);
                bool holdBlackNow = foliageShown && waitCovered && (alreadyHeldBlack || waitPendingBlack || CoverIsBlack(snapshot) || BlackFadeDrawn(snapshot));
                Effects.ScreenFilterView.HoldBlack = holdBlackNow;
                if (holdBlackNow && room.Length > 0)
                {
                    _waitHeldBlack = true;
                    _waitHeldBlackRoom = room;
                }
                else if (room != _waitHeldBlackRoom || !foliageShown)
                {
                    _waitHeldBlack = false;
                    _waitHeldBlackRoom = "";
                }
                return;
            }
            // Lane B427: while interactive Battle Results covers the world on a non-parked return, let setup run in
            // the background without pause-locking results input, counting uncovered frames, or locking out a reveal
            // hold when results closes. Once Results enters its closing states or translucent GlassFade tail, resume
            // normal cover latching and reveal-hold so cold returns cannot pop in late.
            bool battleEndOpen = snapshot?.Menus.BattleEnd.Open == true;
            bool battleEndClosing = battleEndOpen && UI.ResultsBackdropCapture.IsClosingState(snapshot!.Menus.BattleEnd.State);
            bool viewBackdropOpen = UI.Ui.Instance?.Battle?.End?.BackdropOpen == true;
            bool resultsCovering = FoliageBattlePark.IsInteractiveResults(
                battleEndOpen, battleEndClosing, viewBackdropOpen, UI.Ui.Instance?.Battle?.End?.Covering == true);
            if (resultsCovering)
            {
                if (_revealHold.Holding) ReleaseRevealHold(_revealHold.ForceRelease(now));
                _waitHeldBlack = false;
                _waitHeldBlackRoom = "";
                Effects.ScreenFilterView.HoldBlack = false;
                return;
            }
            bool settingUp = _setup != null && !Ready && _setup.Room == room;
            bool waitHeldBlackHandoff = FoliageBattlePark.ShouldContinueWaitBlackCover(_waitHeldBlack, _waitHeldBlackRoom, room, foliageShown);
            _waitHeldBlack = false;
            _waitHeldBlackRoom = "";
            bool covered = waitHeldBlackHandoff || ScreenCovered(snapshot);
            bool running = !NoRevealHold && host != null && host.Game is { IsRunning: true } && world != null
                && Setup.SetupFlow.Instance is not { Covering: true }
                && Media.MovieView.Instance is not { IsActive: true };
            bool allowed = HoldAllowed(running, foliageShown, world != null ? world.MapLevel : "", room, snapshot?.World.Level);
            // The game entered a room under its black, but FFXU still shows the last one (StateView3D holds it for the
            // new room's map or characters while the game runs on): the game's fade-in starts meanwhile, so the room
            // would arrive half faded in, plants still to come. Keep the black drawn until the room shows (capped);
            // the reveal hold below takes over from there. Classic and Foliage Off draw the game's fade as it is.
            string gameRoom = snapshot?.World.Level ?? "";
            bool pending = running && foliageShown && world!.MapLevel != gameRoom
                && gameRoom.StartsWith("/map/", StringComparison.Ordinal);
            if (pending)
            {
                if (gameRoom != _pendingRoom) { _pendingRoom = gameRoom; _pendingSince = now; _pendingCovered = false; }
                // the black may settle a frame or two after the game moved on (a save loaded from the title): once it
                // is black while the room waits, the room is kept black until it shows
                if (now - _pendingSince >= PendingBlackLimitSeconds) _pendingCovered = false;
                else if (covered && CoverIsBlack(snapshot)) _pendingCovered = true;
            }
            else if (gameRoom != _pendingRoom || room != gameRoom) { _pendingRoom = ""; _pendingCovered = false; }
            // the room just shown arrives covered by the black kept for it
            bool pendingBlack = !pending && _pendingCovered && room == _pendingRoom;
            if (pendingBlack) covered = true;
            // a room whose first look comes while the game's black fade-in is still drawn at any strength (a save loaded
            // from the title: the fade-in ran on during the load) is held under full black too: its first picture is ours
            bool fadeInBlack = !covered && allowed && settingUp && room != _revealHold.Room && BlackFadeDrawn(snapshot);
            if (fadeInBlack) covered = true;
            bool blackCover = waitHeldBlackHandoff || pendingBlack || fadeInBlack || (covered && CoverIsBlack(snapshot));
            // the measure behind the check: frames the room is drawn, uncovered, before its foliage is revealed
            if (room != _uncoveredRoom) { _uncoveredRoom = room; UncoveredFramesBeforeReveal = 0; }
            // a held room is drawn under the game's cover, so it counts as covered
            if (settingUp && foliageShown && !covered && !_revealHold.Holding && world != null && world.MapLevel == room) UncoveredFramesBeforeReveal++;
            bool firstLook = settingUp && room != _revealHold.Room;
            var decision = _revealHold.Step(room, settingUp, covered, allowed, now);
            if (firstLook && decision != FoliageRevealHold.Decision.Hold)
                Debug.Log(FormattableString.Invariant(
                    $"ffx foliage: {room} shown without a reveal hold (covered={covered}, allowed={allowed}, fade filter {FadeFilterAlpha(host?.View.Current):F2})"));
            if (decision == FoliageRevealHold.Decision.Hold && host != null)
            {
                host.HoldPause(_revealPauseOwner, true, out bool refused);
                if (refused)
                {
                    // lane B520 item 1: GameHost already took the refused hold back
                    _revealHost = null;
                    _revealHold.ForceRelease(now);
                    _holdBlack = false;
                    Debug.LogWarning($"ffx foliage: reveal hold for {room} refused: {host.Game?.LastError}");
                }
                else
                {
                    _revealHost = host;
                    _holdBlack = blackCover;
                    Debug.Log($"ffx foliage: holding {room} under its cover until the foliage is revealed");
                }
            }
            else
            {
                ReleaseRevealHold(decision);
                if (!_revealHold.Holding) _holdBlack = false;
            }
            // the shown room's black is kept only for its first look; after that the hold (or nothing) decides
            if (!pending && room == _pendingRoom) { _pendingRoom = ""; _pendingCovered = false; }
            Effects.ScreenFilterView.HoldBlack = (_revealHold.Holding && _holdBlack) || (pending && _pendingCovered);
        }

        private string _pendingRoom = "";
        private bool _pendingCovered;
        private double _pendingSince;
        private bool _holdBlack;
        private bool _waitHeldBlack;
        private string _waitHeldBlackRoom = "";

        private void ReleaseRevealHold(FoliageRevealHold.Decision decision)
        {
            if (decision != FoliageRevealHold.Decision.Release && decision != FoliageRevealHold.Decision.TimedOutRelease) return;
            (_revealHost ?? GameHost.Instance)?.HoldPause(_revealPauseOwner, false);
            _revealHost = null;
            if (decision == FoliageRevealHold.Decision.TimedOutRelease)
                Debug.LogWarning($"ffx foliage: {_revealHold.Room}: the foliage was not ready after {_revealHold.LimitSeconds:F1} s; showing the room without it");
            else
                Debug.Log($"ffx foliage: {_revealHold.Room}: reveal hold released after {_revealHold.LastHoldMs:F0} ms");
        }

        /// <summary>Lane B404 round 4: how many of the palette's colours wear their texture (the log).</summary>
        private static string TexturedSkins(FloraMacalania.Palette p)
        {
            int n = 0, all = p.LeafSkins.Count + p.GroundSkins.Count;
            foreach (var s in p.LeafSkins) if (s.MaterialIndex >= 0) n++;
            foreach (var s in p.GroundSkins) if (s.MaterialIndex >= 0) n++;
            return n + "/" + all;
        }

        /// <summary>
        /// Lane B578: work started on another frame worker and joined later. Whichever thread claims it first runs it: the
        /// joining thread runs it itself when no worker took it yet, so a full pool can never leave the join waiting.
        /// </summary>
        internal sealed class SideWork<T> where T : class
        {
            private readonly Func<T> _work;
            private readonly ManualResetEventSlim _done = new ManualResetEventSlim(false);
            private int _claimed;
            private T? _result;
            private Exception? _error;

            internal SideWork(Func<T> work) { _work = work; }

            /// <summary>Whether a frame worker (not the joining thread) ran the work.</summary>
            internal bool RanBeside { get; private set; }

            /// <summary>Queues the work on a frame worker. A cancelled room never starts it there (review r4 #2): a worker that
            /// picks it up after the cancel leaves it, and a later Join (if the room still gets one) runs it itself.</summary>
            internal void Start(CancellationToken ct) => FrameWorkers.Run(() => { if (!ct.IsCancellationRequested) Claim(true); }, ct);

            private void Claim(bool beside)
            {
                if (Interlocked.Exchange(ref _claimed, 1) != 0) return;
                RanBeside = beside;
                try { _result = _work(); }
                catch (Exception e) { _error = e; }
                finally { _done.Set(); }
            }

            /// <summary>The work's result (its exception rethrown), running it here if no worker has started it.</summary>
            internal T? Join()
            {
                Claim(false);
                _done.Wait();
                if (_error != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(_error).Throw();
                return _result;
            }
        }

        /// <summary>Lane B578: the Moonflow's copies: water from the room's level water triangles, banks from solid ground.</summary>
        private static FloraMoonflow.BuiltData ComputeMoonflow(RoomSetup setup, RoomMap.WalkGeometry floor, FloraGroundSupport? support,
            List<FloraMoonflow.Donor> donors)
        {
            long began = Stopwatch.GetTimestamp();
            FloraUnderwater.WaterSurface? surface = null;
            if (setup.WaterLevel != null)
            {
                surface = new FloraUnderwater.WaterSurface();
                for (int pi = 0; pi < setup.Parts.Count; pi++)
                {
                    var wp = setup.Parts[pi];
                    if (!wp.IsLevelWater) continue;
                    var wmd = wp.MeshData;
                    int limit = Math.Min(wmd.SubmeshTris.Length, wp.MatIndices.Length);
                    for (int s = 0; s < limit; s++)
                    {
                        int mi = wp.MatIndices[s];
                        if (mi >= 0 && setup.MatInfos[mi].IsWater) surface.AddMesh(wmd.Vertices, wmd.SubmeshTris[s], wp.ToWorld);
                    }
                }
                if (!surface.HasTriangles) surface = null;
            }
            var wl = setup.WaterLevel;
            var area = setup.WaterArea;
            var r = floor.FieldRect;
            float FromWalk(Vector3 at)
            {
                var f = floor.SampleField(at.x, at.z);
                float dx = Mathf.Max(0, Mathf.Max(r.x - at.x, at.x - (r.x + r.z)));
                float dz = Mathf.Max(0, Mathf.Max(r.y - at.z, at.z - (r.y + r.w)));
                return f.x + Mathf.Sqrt(dx * dx + dz * dz);
            }
            var site = new FloraMoonflow.Site
            {
                FromWalk = FromWalk,
                // on the room's own water (a water triangle over the point) and no bank rising out of it there
                OnWater = at => surface != null && wl is { } level
                    && surface.TryWaterAbove(at.x, level - 30f, at.z, 0f, out float wy) && Mathf.Abs(wy - level) < 15f
                    // review: no ground from just under the water's level up (a sandbar at level+0.5 is no water)
                    && (support == null || !support.TryFindGround(new Vector3(at.x, level - 2f, at.z), null, default, out _, 0f, 32f)),
                Ground = at => support != null && support.TryFindGround(at, wl, area, out float gy, 15f, 10f) ? gy : (float?)null,
            };
            uint seed = FloraMoonflow.RoomSeed(setup.Room);
            var data = FloraMoonflow.ComputeData(donors, FloraMoonflow.Look, setup.High, site, seed);
            data.Log = "ffx flora set: " + setup.Room + ": " + data.Log + ", worker "
                + ((Stopwatch.GetTimestamp() - began) * 1000.0 / Stopwatch.Frequency).ToString("F1", System.Globalization.CultureInfo.InvariantCulture) + " ms";
            return data;
        }

        /// <summary>
        /// Lane B404: classifies the room's map materials with the general scene classifier (the census's facts, measured
        /// here from the room's own meshes and walk floor in metres; islands are not welded at run time, so the rules read
        /// each material as one piece), then grows the region's set (Macalania: crystal undergrowth, sprays, flowers, edge
        /// shards, motes) on the natural ground it finds, in the colours of the room's own crystal and ice textures.
        /// Nothing outside a region set, indoors or without a walk floor.
        /// </summary>
        private static void ComputeRegionSet(RoomSetup setup, WorkerOutput output, RoomMap.WalkGeometry? floor, bool indoorRoom,
            Func<Vector3, bool> accept, Color32[]?[] tiles, CancellationToken ct)
        {
            if (setup.RegionSet == FloraSet.Default || indoorRoom || floor == null || floor.FieldSize <= 0) return;
            if (!FloraRegions.ClassifiesScene(setup.RegionSet) && setup.HeroPlacements.Count == 0)
            {
                // lane B578: a set with no crystal pieces, lake or vine restyle (the Moonflow) skips the classifier's
                // pass over every triangle (94 ms of worker time in genk01, for nothing placed)
                output.RegionLog = "ffx flora set: " + setup.Room + ": " + setup.RegionSet + " (no scene classes: this set places no crystal pieces)";
                return;
            }
            long began = Stopwatch.GetTimestamp();
            int matCount = setup.MatInfos.Count;
            const float m = .1f, m2 = .01f; // Unity units to metres, and square units to m²
            var lo = new Vector2[matCount];
            var hi = new Vector2[matCount];
            var level = new float[matCount];
            var allTris = new int[matCount];
            var skyTris = new int[matCount];
            var seen = new int[matCount];
            var visible = new bool[matCount];
            var fromWalk = new List<float>?[matCount];
            var aboveWalk = new List<float>?[matCount];
            var lightSum = new Vector4[matCount]; // the baked vertex light on each material (rgb sum, w count)
            var lightSamples = new List<Color>?[matCount]; // lane B558: a few of them, for the lake's warm-ground gate
            var texelMetres = new List<float>?[matCount]; // lane B561: metres of surface per texture repeat (the hero pieces' scale)
            for (int i = 0; i < matCount; i++) { lo[i] = new Vector2(float.MaxValue, float.MaxValue); hi[i] = -lo[i]; }
            var islands = new SceneIslands();
            var r = floor.FieldRect;
            for (int pi = 0; pi < setup.Parts.Count; pi++)
            {
                ct.ThrowIfCancellationRequested();
                var p = setup.Parts[pi];
                var md = p.MeshData;
                int subCount = Math.Min(md.SubmeshTris.Length, p.MatIndices.Length);
                for (int s = 0; s < subCount; s++)
                {
                    int mi = p.MatIndices[s];
                    if (mi < 0 || !setup.MatInfos[mi].IsClassicMap) continue;
                    if (p.Visible || LegacyPlacement) visible[mi] = true;
                    var tris = md.SubmeshTris[s];
                    int stride = Math.Max(1, output.MatMeasures[mi].Triangles / 256);
                    bool hasCol = md.Colours.Length == md.Vertices.Length;
                    var uvs = setup.MatInfos[mi].Uv1 && md.Uv1.Length == md.Vertices.Length ? md.Uv1 : md.Uv0;
                    bool hasUv = uvs.Length == md.Vertices.Length;
                    for (int t = 0; t + 2 < tris.Length; t += 3)
                    {
                        var a = p.ToWorld.MultiplyPoint3x4(md.Vertices[tris[t]]);
                        var b = p.ToWorld.MultiplyPoint3x4(md.Vertices[tris[t + 1]]);
                        var c = p.ToWorld.MultiplyPoint3x4(md.Vertices[tris[t + 2]]);
                        var n = Vector3.Cross(b - a, c - a);
                        float len = n.magnitude;
                        if (len <= 0) continue;
                        allTris[mi]++;
                        islands.Add(mi, a, b, c);
                        if (p.IsSky) skyTris[mi]++;
                        if (Mathf.Abs(n.y) > .7f * len) level[mi] += len * .5f;
                        lo[mi] = Vector2.Min(lo[mi], Vector2.Min(new Vector2(a.x, a.z), Vector2.Min(new Vector2(b.x, b.z), new Vector2(c.x, c.z))));
                        hi[mi] = Vector2.Max(hi[mi], Vector2.Max(new Vector2(a.x, a.z), Vector2.Max(new Vector2(b.x, b.z), new Vector2(c.x, c.z))));
                        if (seen[mi]++ % stride != 0) continue;
                        if (hasCol)
                        {
                            var vc = md.Colours[tris[t]];
                            lightSum[mi] += new Vector4(vc.r, vc.g, vc.b, 1f);
                            var ls8 = lightSamples[mi] ??= new List<Color>(LakeLightSamples);
                            // every 32nd sampled triangle, so the samples spread over the whole material
                            if (ls8.Count < LakeLightSamples && (seen[mi] / stride) % 32 == 1) ls8.Add(vc);
                            else if (ls8.Count == 0) ls8.Add(vc);
                        }
                        if (hasUv)
                        {
                            // the texture's scale on the room's own surface: world size over texture size (both doubled areas)
                            float tm = FloraHeroes.TexelMetresOf(len, uvs[tris[t]], uvs[tris[t + 1]], uvs[tris[t + 2]], m);
                            if (tm > 0f) (texelMetres[mi] ??= new List<float>()).Add(tm);
                        }
                        var centre = (a + b + c) * (1f / 3f);
                        var f = floor.SampleField(centre.x, centre.z);
                        float dx = Mathf.Max(0, Mathf.Max(r.x - centre.x, centre.x - (r.x + r.z)));
                        float dz = Mathf.Max(0, Mathf.Max(r.y - centre.z, centre.z - (r.y + r.w)));
                        (fromWalk[mi] ??= new List<float>()).Add((f.x + Mathf.Sqrt(dx * dx + dz * dz)) * m);
                        (aboveWalk[mi] ??= new List<float>()).Add((centre.y - f.y) * m);
                    }
                }
            }
            float walkArea = 0;
            var fv = floor.FloorVertices;
            for (int t = 0; t + 2 < fv.Length && t + 2 < floor.FloorColours.Length; t += 3)
                if (floor.FloorColours[t].r == 0) walkArea += Vector3.Cross(fv[t + 1] - fv[t], fv[t + 2] - fv[t]).magnitude * .5f * m2;

            var pieces = islands.Measure(matCount, m);
            // lane B561: each material's texture scale on the room's surfaces, once, for the hero pieces' skins
            var texelMedian = new float[matCount];
            for (int mi = 0; mi < matCount; mi++) texelMedian[mi] = Median(texelMetres[mi]);
            var kinds = new SceneKind[matCount];
            var sources = new List<FloraMacalania.PaletteSource>();
            var census = new Dictionary<SceneKind, int>();
            for (int mi = 0; mi < matCount; mi++)
            {
                var info = setup.MatInfos[mi];
                if (!info.IsClassicMap || allTris[mi] == 0) continue;
                string name = (info.Name ?? "").ToLowerInvariant();
                var facts = new SceneMaterialFacts
                {
                    Measures = output.MatMeasures[mi],
                    Foliage = output.MatKinds[mi],
                    Water = info.IsWater,
                    Additive = name.Contains("additive"),
                    Blended = info.DstBlend > .5f,
                    UvScroll = name.Contains("uvanimation"),
                    IceShader = name.Contains("ice"),
                    SkyFlag = skyTris[mi] * 2 > allTris[mi],
                    MinY = output.MatMinY[mi] * m,
                    MaxY = output.MatMaxY[mi] * m,
                    Width = Mathf.Max(hi[mi].x - lo[mi].x, hi[mi].y - lo[mi].y) * m,
                    FromWalk = Median(fromWalk[mi]),
                    AboveWalk = Median(aboveWalk[mi]),
                    WalkArea = walkArea,
                    LevelArea = level[mi] * m2,
                    Islands = pieces[mi].Count,
                    IslandHeight = pieces[mi].Height,
                    IslandWidth = pieces[mi].Width,
                    IslandTris = pieces[mi].Tris,
                };
                var kind = SceneClassifier.Classify(facts);
                kinds[mi] = kind;
                census[kind] = census.TryGetValue(kind, out int k) ? k + 1 : 1;
                if (visible[mi] && (SceneClassifier.IsCrystal(kind) || kind == SceneKind.GroundIce))
                {
                    var x = output.MatMeasures[mi];
                    var mc = info.MaterialColour;
                    // the texture's windows and glow from the worker's copy of it (the region set's pieces wear them)
                    var texels = info.TextureIndex >= 0 && info.TextureIndex < tiles.Length ? tiles[info.TextureIndex] : null;
                    Color glow = default, worn = default;
                    var windows = setup.RegionSet == FloraSet.Default ? null
                        : FloraMacalania.TextureWindows(texels, ProbeSize, info.AlphaTest ? info.AlphaThreshold : 0f, out glow, out worn);
                    var ls = lightSum[mi];
                    sources.Add(new FloraMacalania.PaletteSource
                    {
                        Kind = kind,
                        Mean = new Color(Mathf.Clamp01(x.MeanR * mc.x), Mathf.Clamp01(x.MeanG * mc.y), Mathf.Clamp01(x.MeanB * mc.z)),
                        Triangles = x.Triangles,
                        MaterialIndex = mi,
                        Windows = windows,
                        Glow = windows != null ? new Color(Mathf.Clamp01(glow.r * mc.x), Mathf.Clamp01(glow.g * mc.y), Mathf.Clamp01(glow.b * mc.z)) : default,
                        Worn = windows != null ? new Color(Mathf.Clamp01(worn.r * mc.x), Mathf.Clamp01(worn.g * mc.y), Mathf.Clamp01(worn.b * mc.z)) : default,
                        Light = ls.w > 0 ? new Color(ls.x / ls.w, ls.y / ls.w, ls.z / ls.w, 1f) : default,
                    });
                }
            }
            output.SceneKinds = kinds;

            // Lane B548: a frozen lake (Macalania's set, a lake's level ice, no crystal trees) wears the lake on its own
            // ice, snow and banks instead of the B404 pieces; --crystal-look=current|frost|rooted|accents keeps the old.
            int iceTris = 0, crystalTrees = 0, crystalPlants = 0;
            for (int mi = 0; mi < matCount; mi++)
            {
                if (kinds[mi] == SceneKind.GroundIce) iceTris += allTris[mi];
                else if (kinds[mi] == SceneKind.CrystalTree) crystalTrees++;
                else if (kinds[mi] == SceneKind.CrystalFoliage && allTris[mi] > 0) crystalPlants++;
            }
            bool lakeRoom = FloraLake.IsLakeRoom(setup.RegionSet, iceTris, crystalTrees);
            // lane B549: the forest rooms (crystal trees or a few crystal plant mats, not a lake) wear FloraForest instead
            bool forestRoom = FloraMacalania.IsForestRoom(setup.RegionSet, lakeRoom, crystalTrees, crystalPlants);
            var look = FloraMacalania.RoomLook(lakeRoom, forestRoom, FloraMacalania.LookArg);
            var lakeKinds = new Dictionary<SceneKind, (int Mats, int Deep)>();
            int lakeMats = 0, lakeDeep = 0, lakeTris = 0, lakeWarm = 0;
            if (look == FloraMacalania.CrystalLook.Lake && setup.LakeSupported && setup.FoliageBuilt)
            {
                for (int mi = 0; mi < matCount; mi++)
                {
                    var info = setup.MatInfos[mi];
                    if (!info.IsClassicMap || allTris[mi] == 0) continue;
                    var why = output.MatNeedsPlantCopy[mi] ? "plant" : skyTris[mi] * 2 > allTris[mi] ? "sky"
                        : FloraLake.Refusal(kinds[mi], output.MatMeasures[mi], info.DstBlend, info.ZWrite, info.Emissiveness);
                    if (why == null && !LegacyLakeGate)
                    {
                        // lane B558 (review finding 4): warm ground the shader's mask never touches keeps the game's material
                        var texels = info.TextureIndex >= 0 && info.TextureIndex < tiles.Length ? tiles[info.TextureIndex] : null;
                        float share = FloraLake.MaskShare(texels, ProbeSize, info.AlphaTest ? info.AlphaThreshold : 0f, info.MaterialColour,
                            setup.ColourScale, lightSamples[mi], FloraLake.MinMaskShare);
                        if (share < FloraLake.MinMaskShare) { why = "warm"; lakeWarm++; }
                    }
                    if (why != null) { output.MatLakeRefusal[mi] = why; continue; }
                    bool deep = FloraLake.IsDeepIce(kinds[mi], output.MatMeasures[mi]);
                    output.MatNeedsLakeCopy[mi] = true;
                    output.MatLakeDeep[mi] = deep;
                    lakeMats++;
                    if (deep) lakeDeep++;
                    lakeTris += allTris[mi];
                    var had = lakeKinds.TryGetValue(kinds[mi], out var kc) ? kc : default;
                    lakeKinds[kinds[mi]] = (had.Mats + 1, had.Deep + (deep ? 1 : 0));
                }
            }
            var lakeLine = new System.Text.StringBuilder();
            lakeLine.Append("ffx flora lake: ").Append(setup.Room).Append(": ")
                .Append(lakeRoom ? "frozen lake" : "not a lake").Append(" (ice ").Append(iceTris).Append(" tris, ")
                .Append(crystalTrees).Append(" crystal tree mat(s)), look ").Append(look).Append(", ")
                .Append(lakeMats).Append(" mat(s) ").Append(lakeTris).Append(" tris (").Append(lakeDeep).Append(" deep ice) [");
            bool firstKind = true;
            foreach (var kv in lakeKinds)
            {
                if (!firstKind) lakeLine.Append(", ");
                firstKind = false;
                lakeLine.Append(kv.Key).Append(' ').Append(kv.Value.Mats);
                if (kv.Value.Deep > 0) lakeLine.Append(" (").Append(kv.Value.Deep).Append(" deep)");
            }
            lakeLine.Append("]; deep ice ").Append(lakeDeep > 0 ? "on" : "none").Append(", snow + wind on the rest; ")
                .Append(lakeWarm).Append(" warm mat(s) keep the game's");
            output.LakeLog = lakeLine.ToString();

            var palette = FloraMacalania.Palette.From(sources);
            output.VineTint = FloraMacalania.VineTint(setup.RegionSet, palette);
            output.VineSkin = FloraMacalania.VineSkin(setup.RegionSet, palette);

            var anchors = new List<FloraMacalania.Anchor>();
            if (setup.FoliageBuilt && !palette.IsEmpty && look != FloraMacalania.CrystalLook.Lake)
            {
                for (int pi = 0; pi < setup.Parts.Count; pi++)
                {
                    var p = setup.Parts[pi];
                    if (!p.Visible && !LegacyPlacement) continue;
                    var md = p.MeshData;
                    int subCount = Math.Min(md.SubmeshTris.Length, p.MatIndices.Length);
                    for (int s = 0; s < subCount; s++)
                    {
                        int mi = p.MatIndices[s];
                        if (mi < 0 || !setup.MatInfos[mi].IsClassicMap) continue;
                        var kind = kinds[mi];
                        if (!FloraMacalania.GrowsOn(kind) && kind != SceneKind.Water) continue;
                        anchors.Add(new FloraMacalania.Anchor
                        {
                            Vertices = md.Vertices,
                            Normals = md.Normals.Length == md.Vertices.Length ? md.Normals : null,
                            Colours = md.Colours.Length == md.Vertices.Length ? md.Colours : null,
                            Triangles = md.SubmeshTris[s],
                            LocalToWorld = p.ToWorld,
                            MaterialIndex = mi,
                            Kind = kind,
                        });
                    }
                }
                ct.ThrowIfCancellationRequested();
                output.Crystal = FloraMacalania.ComputeData(setup.RegionSet, anchors, palette, floor, setup.WaterLevel, setup.High, accept,
                    look);
            }

            var line = new System.Text.StringBuilder();
            line.Append("ffx flora set: ").Append(setup.Room).Append(": ").Append(setup.RegionSet)
                .Append(" (look ").Append(look).Append(')')
                .Append(", palette ").Append(palette.Leaves.Count).Append(" leaf + ").Append(palette.Grounds.Count).Append(" ground colour(s)")
                .Append(", vines ").Append(output.VineTint.w > .5f ? "crystal" : "general").Append(", kinds [");
            bool first = true;
            foreach (var kv in census)
            {
                if (!first) line.Append(", ");
                first = false;
                line.Append(kv.Key).Append(' ').Append(kv.Value);
            }
            var built = output.Crystal;
            line.Append("], ").Append(anchors.Count).Append(" anchor submesh(es), ");
            if (built != null)
                line.Append(built.AllItems.Count).Append(" piece(s) (").Append(built.KindCount[FloraMacalania.Cover]).Append(" cover, ")
                    .Append(built.KindCount[FloraMacalania.Spray]).Append(" spray, ").Append(built.KindCount[FloraMacalania.Flower]).Append(" flower, ")
                    .Append(built.KindCount[FloraMacalania.Shard]).Append(" shard, ").Append(built.KindCount[FloraMacalania.Mote]).Append(" mote; expected ")
                    .Append(built.Expected.ToString("F0", System.Globalization.CultureInfo.InvariantCulture)).Append(", cap scale ")
                    .Append(built.CapScale.ToString("F2", System.Globalization.CultureInfo.InvariantCulture)).Append("; ")
                    .Append(built.Groups.Count).Append(" draw(s), textures ").Append(TexturedSkins(palette)).Append("), ");
            line.Append("walk ").Append(walkArea.ToString("F0", System.Globalization.CultureInfo.InvariantCulture)).Append(" m², worker ")
                .Append(((Stopwatch.GetTimestamp() - began) * 1000.0 / Stopwatch.Frequency).ToString("F1", System.Globalization.CultureInfo.InvariantCulture)).Append(" ms");
            line.Append('\n').Append(output.LakeLog);
            if (RegionSetLog)
                for (int mi = 0; mi < matCount; mi++)
                    if (setup.MatInfos[mi].IsClassicMap && allTris[mi] > 0)
                        line.Append("\nffx flora set: ").Append(setup.Room).Append(" mat ").Append(mi).Append(' ').Append(setup.MatInfos[mi].Name)
                            .Append(" -> ").Append(kinds[mi]).Append(" (").Append(allTris[mi]).Append(" tris, foliage ").Append(output.MatKinds[mi])
                            .Append(", hue ").Append(SceneClassifier.Hue(output.MatMeasures[mi]).ToString("F0", System.Globalization.CultureInfo.InvariantCulture))
                            .Append(", sat ").Append(output.MatMeasures[mi].Saturation.ToString("F2", System.Globalization.CultureInfo.InvariantCulture))
                            .Append(", lum ").Append(output.MatMeasures[mi].MeanLum.ToString("F2", System.Globalization.CultureInfo.InvariantCulture))
                            .Append(", up ").Append(output.MatMeasures[mi].UprightShare.ToString("F2", System.Globalization.CultureInfo.InvariantCulture))
                            .Append(", aw ").Append(Median(aboveWalk[mi]).ToString("F1", System.Globalization.CultureInfo.InvariantCulture))
                            .Append(", fw ").Append(Median(fromWalk[mi]).ToString("F1", System.Globalization.CultureInfo.InvariantCulture))
                            .Append(", level ").Append((level[mi] * m2).ToString("F0", System.Globalization.CultureInfo.InvariantCulture)).Append(" m²")
                            .Append(", pieces ").Append(pieces[mi].Count).Append(" of ")
                            .Append(pieces[mi].Height.ToString("F1", System.Globalization.CultureInfo.InvariantCulture)).Append('x')
                            .Append(pieces[mi].Width.ToString("F1", System.Globalization.CultureInfo.InvariantCulture)).Append(" m, ")
                            .Append(pieces[mi].Tris.ToString("F0", System.Globalization.CultureInfo.InvariantCulture)).Append(" tris)")
                            .Append(output.MatNeedsLakeCopy[mi] ? (output.MatLakeDeep[mi] ? " lake deep" : " lake")
                                : output.MatLakeRefusal[mi] != null ? " lake no: " + output.MatLakeRefusal[mi] + LakeStates(setup.MatInfos[mi], output.MatMeasures[mi]) : "");
            output.RegionLog = line.ToString();

            // Lane B550: the region's hero pieces. Each wears the room's own material of its sort (its blue ice, snow, crystal
            // or wall), chosen from every visible map material by what its texture looks like, and keeps clear of the walk.
            if (setup.FoliageBuilt && setup.HeroPlacements.Count > 0 && setup.HeroMeshTexts != null)
            {
                ct.ThrowIfCancellationRequested();
                var skinSources = new List<FloraHeroes.SkinSource>();
                for (int mi = 0; mi < matCount; mi++)
                {
                    var info = setup.MatInfos[mi];
                    if (!info.IsClassicMap || allTris[mi] == 0 || !visible[mi] || info.DstBlend > .5f) continue;
                    var x = output.MatMeasures[mi];
                    var mc = info.MaterialColour;
                    var ls = lightSum[mi];
                    skinSources.Add(new FloraHeroes.SkinSource
                    {
                        Kind = kinds[mi],
                        IceShader = (info.Name ?? "").IndexOf("ice", StringComparison.OrdinalIgnoreCase) >= 0,
                        Hue = SceneClassifier.Hue(x),
                        Saturation = x.Saturation,
                        Luminance = x.MeanLum,
                        Triangles = allTris[mi],
                        MaterialIndex = mi,
                        Mean = new Color(Mathf.Clamp01(x.MeanR * mc.x), Mathf.Clamp01(x.MeanG * mc.y), Mathf.Clamp01(x.MeanB * mc.z)),
                        Light = ls.w > 0 ? new Color(ls.x / ls.w, ls.y / ls.w, ls.z / ls.w, 1f) : default,
                        TexelMetres = texelMedian[mi], // lane B561: the pieces' painted strokes at the room's size
                    });
                }
                var skins = FloraHeroes.ChooseSkins(skinSources);
                // each chosen skin's brightest colour from the worker's copy of its texture (the light through thin ice)
                foreach (var skin in skins.Of)
                {
                    if (skin == null || skin.MaterialIndex < 0) continue;
                    var info = setup.MatInfos[skin.MaterialIndex];
                    var texels = info.TextureIndex >= 0 && info.TextureIndex < tiles.Length ? tiles[info.TextureIndex] : null;
                    if (texels == null) continue;
                    FloraMacalania.TextureWindows(texels, ProbeSize, info.AlphaTest ? info.AlphaThreshold : 0f, out var glow, out _);
                    var mc = info.MaterialColour;
                    if (glow.maxColorComponent > 0f)
                        skin.Glow = new Color(Mathf.Clamp01(glow.r * mc.x), Mathf.Clamp01(glow.g * mc.y), Mathf.Clamp01(glow.b * mc.z));
                }
                RoomMap.WalkGeometry walk = floor;
                Vector2 Field(float px, float pz)
                {
                    var f = walk.SampleField(px, pz);
                    float dx = Mathf.Max(0, Mathf.Max(r.x - px, px - (r.x + r.z)));
                    float dz = Mathf.Max(0, Mathf.Max(r.y - pz, pz - (r.y + r.w)));
                    return new Vector2(f.x + Mathf.Sqrt(dx * dx + dz * dz), f.y);
                }
                output.Heroes = FloraHeroes.PlanRoom(setup.Room, setup.HeroPlacements, setup.HeroMeshTexts, skins, Field);
            }

            // Lane B549: the forest's crystal plants, their light, the living wood and the air (mcfr rooms).
            if (look == FloraMacalania.CrystalLook.Forest && setup.FoliageBuilt && !FloraForest.IsOff(FloraForest.Arg))
            {
                ct.ThrowIfCancellationRequested();
                output.Forest = FloraForest.ComputeData(ForestInputs(setup, kinds, allTris, visible, output, floor, accept, tiles));
                output.RegionLog = (output.RegionLog ?? "") + "\n" + output.Forest.Log;
            }
        }

        /// <summary>Lane B549: what FloraForest's worker needs of the room (its visible map surfaces, materials and walk).</summary>
        private static FloraForest.Inputs ForestInputs(RoomSetup setup, SceneKind[] kinds, int[] allTris, bool[] visible,
            WorkerOutput output, RoomMap.WalkGeometry floor, Func<Vector3, bool> accept, Color32[]?[] tiles)
        {
            int matCount = setup.MatInfos.Count;
            var inputs = new FloraForest.Inputs
            {
                Room = setup.Room ?? "",
                Materials = new FloraForest.MatFacts[matCount],
                Accept = accept,
                Strengths = FloraForest.Strengths,
                High = setup.High,
            };
            for (int mi = 0; mi < matCount; mi++)
            {
                var info = setup.MatInfos[mi];
                var x = output.MatMeasures[mi];
                var facts = new FloraForest.MatFacts
                {
                    Kind = kinds[mi],
                    Saturation = x.Saturation,
                    Luminance = x.MeanLum,
                    Opaque = info.IsClassicMap && info.DstBlend < .5f && info.ZWrite > .5f,
                };
                if (FloraForest.IsCrystal(kinds[mi]) && info.TextureIndex >= 0 && info.TextureIndex < tiles.Length
                    && tiles[info.TextureIndex] is { } texels)
                {
                    FloraMacalania.TextureWindows(texels, ProbeSize, info.AlphaTest ? info.AlphaThreshold : 0f, out var glow, out _);
                    var mc = info.MaterialColour;
                    facts.Glow = new Color(Mathf.Clamp01(glow.r * mc.x), Mathf.Clamp01(glow.g * mc.y), Mathf.Clamp01(glow.b * mc.z));
                }
                inputs.Materials[mi] = facts;
            }
            for (int pi = 0; pi < setup.Parts.Count; pi++)
            {
                var p = setup.Parts[pi];
                if (p.IsSky || (!p.Visible && !LegacyPlacement)) continue;
                var md = p.MeshData;
                int subCount = Math.Min(md.SubmeshTris.Length, p.MatIndices.Length);
                for (int s = 0; s < subCount; s++)
                {
                    int mi = p.MatIndices[s];
                    if (mi < 0 || mi >= matCount || !setup.MatInfos[mi].IsClassicMap || allTris[mi] == 0 || !visible[mi]) continue;
                    inputs.Sources.Add(new FloraForest.SourceMesh
                    {
                        Vertices = md.Vertices,
                        Normals = md.Normals.Length == md.Vertices.Length ? md.Normals : null,
                        // review: the set the material samples (FFX_UV1 reads the second), as the ground and grass do;
                        // the copies carry it in both slots and the overlay in its first
                        Uvs = setup.MatInfos[mi].Uv1 && md.Uv1.Length == md.Vertices.Length ? md.Uv1
                            : md.Uv0.Length == md.Vertices.Length ? md.Uv0 : null,
                        Colours = md.Colours.Length == md.Vertices.Length ? md.Colours : null,
                        Triangles = md.SubmeshTris[s],
                        ToWorld = p.ToWorld,
                        MaterialIndex = mi,
                        Kind = kinds[mi],
                    });
                }
            }
            if (floor.FloorVertices.Length > 0)
            {
                var r = floor.FieldRect;
                RoomMap.WalkGeometry walk = floor;
                inputs.Field = (px, pz) =>
                {
                    var f = walk.SampleField(px, pz);
                    float dx = Mathf.Max(0, Mathf.Max(r.x - px, px - (r.x + r.z)));
                    float dz = Mathf.Max(0, Mathf.Max(r.y - pz, pz - (r.y + r.w)));
                    return new Vector2(f.x + Mathf.Sqrt(dx * dx + dz * dz), f.y);
                };
                var fv = floor.FloorVertices;
                for (int t = 0; t + 2 < fv.Length && t + 2 < floor.FloorColours.Length; t += 3)
                    if (floor.FloorColours[t].r == 0) inputs.WalkPoints.Add((fv[t] + fv[t + 1] + fv[t + 2]) / 3f);
            }
            return inputs;
        }

        /// <summary>
        /// Lane B548: every part with a lake material gets the lake in its swap (a part that already has a plan for its
        /// plants, moss or paths takes it there; the others get a plan of their own). Sky parts never.
        /// </summary>
        private static void AddLakePlans(RoomSetup setup, WorkerOutput output)
        {
            bool any = false;
            for (int mi = 0; mi < output.MatNeedsLakeCopy.Length && !any; mi++) any = output.MatNeedsLakeCopy[mi];
            if (!any) return;
            var planned = new Dictionary<ExtractedPart, PartPlan>();
            for (int i = 0; i < output.PartPlans.Count; i++) planned[output.PartPlans[i].Part] = output.PartPlans[i];
            for (int pi = 0; pi < setup.Parts.Count; pi++)
            {
                var p = setup.Parts[pi];
                if (p.IsSky) continue;
                bool hasLake = false;
                for (int i = 0; i < p.MatIndices.Length && !hasLake; i++)
                {
                    int mi = p.MatIndices[i];
                    hasLake = mi >= 0 && output.MatNeedsLakeCopy[mi];
                }
                if (!hasLake) continue;
                if (planned.TryGetValue(p, out var plan)) plan.HasLake = true;
                else output.PartPlans.Add(new PartPlan { Part = p, HasLake = true, Kinds = new FoliageKind[p.MeshData.SubmeshTris.Length] });
            }
        }

        /// <summary>Lane B548 (dev log): a refused lake material's render states, so the census names the gate's inputs.</summary>
        private static string LakeStates(in MaterialInfo info, in FoliageMeasures m)
        {
            var c = System.Globalization.CultureInfo.InvariantCulture;
            float glow = Mathf.Max(info.Emissiveness.x, Mathf.Max(info.Emissiveness.y, info.Emissiveness.z));
            return " (dst " + info.DstBlend.ToString("F0", c) + ", zw " + info.ZWrite.ToString("F0", c) + ", cut " + (info.AlphaTest ? 1 : 0)
                + ", glow " + glow.ToString("F2", c) + ", cool " + (FloraLake.IsCool(m) ? 1 : 0) + ")";
        }

        private static float Median(List<float>? values)
        {
            if (values == null || values.Count == 0) return 0f;
            FFXU.Runtime.Effects.FloatSort.Sort(values); // no Mono comparer per call (lane B315; review B404)
            return values[values.Count / 2];
        }

        /// <summary>Lane B404 (dev): one log line per map material with its scene kind and facts (<c>--flora-set-log</c>).</summary>
        private static readonly bool RegionSetLog = BuildFlavor.IsDev && GameSettings.Flag("flora-set-log");

        /// <summary>
        /// Whether a place is the room's ground: within reach of the walk mesh's floor, no higher above the nearest floor
        /// than a slope rising from it would be (a hillside keeps its grass; a canopy or a roof over the floor doesn't).
        /// </summary>
        internal static bool OnGround(RoomMap.WalkGeometry floor, Vector3 at)
        {
            var f = floor.SampleField(at.x, at.z);
            // the field clamps to its edge cells: add the distance from the field's rectangle, so a point far outside
            // it is not read as beside the floor
            var r = floor.FieldRect;
            float dx = Mathf.Max(0, Mathf.Max(r.x - at.x, at.x - (r.x + r.z)));
            float dz = Mathf.Max(0, Mathf.Max(r.y - at.z, at.z - (r.y + r.w)));
            float away = f.x + Mathf.Sqrt(dx * dx + dz * dz), height = f.y;
            // within 8 m of where the party can walk; a gentle slope up from the floor's edge, a steeper one down
            if (away > 80) return false;
            return at.y <= height + 12 + away * .8f && at.y >= height - 30 - away * 1.2f;
        }

        private static bool OnBushGround(RoomMap.WalkGeometry floor, Vector3 at)
        {
            var f = floor.SampleField(at.x, at.z);
            var r = floor.FieldRect;
            float dx = Mathf.Max(0, Mathf.Max(r.x - at.x, at.x - (r.x + r.z)));
            float dz = Mathf.Max(0, Mathf.Max(r.y - at.z, at.z - (r.y + r.w)));
            float away = f.x + Mathf.Sqrt(dx * dx + dz * dz);
            return away <= 60f && at.y <= f.y + 8f + away * .45f && at.y >= f.y - 25f - away * .8f;
        }

        private readonly List<Vector4> _lightDirs = new List<Vector4>(), _lightColours = new List<Vector4>();

        private void Tick(GameHost? host)
        {
            if (PendingSnapshotRelease.Count > 0) ReleasePendingSnapshots();
            // Off and Classic: nothing of the foliage, vines or path detail is drawn, so nothing to set
            if (_applied == FoliageQuality.Off && !_appliedPathBuilt && !_appliedVinesBuilt) return;
            if (_parkedForBattle)
            {
                _moss?.UpdateGlobals(false, _applied);
                _lake?.UpdateGlobals(false, _applied, false);
                _pathDetail?.UpdateGlobals(false);
                return;
            }
            if (_setup != null) StepSetup();
            if (!Ready || (!_shown && !_pathShown && !_vinesShown))
            {
                _moss?.UpdateGlobals(false, _applied);
                _lake?.UpdateGlobals(false, _applied, false);
                _pathDetail?.UpdateGlobals(false);
                return;
            }
            // the game's clock, drawn between updates: still while the game is held, faster at x2
            if (host?.View.Current is { } s)
            {
                long update = s.Update;
                float alpha = host.View.Alpha;
                if (_lastUpdate >= 0 && !s.Menus.EscMenu)
                {
                    double step = (update - _lastUpdate) + (alpha - _lastAlpha);
                    // a load or a jump is not a gust; sheltered canopies drift slower while preserving the seamless 1024 s wrap
                    if (step > 0 && step < 30) _clock += step / 30.0 * Mathf.Max(.05f, WindSpeed);
                }
                _lastUpdate = update; _lastAlpha = alpha;
            }
            if (HeldClock is { } held) _clock = held;
            _clock %= 1024.0;
            _clockFrame = Time.frameCount;
            float rad = WindAngle * Mathf.Deg2Rad;
            Shader.SetGlobalVector(WindId, new Vector4(Mathf.Cos(rad), Mathf.Sin(rad), WindStrength, (float)_clock));
            float calm = 1f - Mathf.Clamp01(WindFlutter);
            Shader.SetGlobalVector(WindCalmId, new Vector4(calm, calm * .9f, 0f, 0f));
            Shader.SetGlobalFloat(ViewFadeOffId, LegacyB295 ? 1f : 0f);
            Shader.SetGlobalVector(WaterId, WaterLevel is { } w ? new Vector4(w, 1, 1, 0) : Vector4.zero);
            Shader.SetGlobalVector(WaterAreaId, new Vector4(WaterArea.xMin, WaterArea.yMin, WaterArea.xMax, WaterArea.yMax));
            Shader.GetGlobalVectorArray("_ffx_light_dirs", _lightDirs);
            Shader.GetGlobalVectorArray("_ffx_light_colours", _lightColours);
            var dirs = _lightDirs; var cols = _lightColours;
            Vector3 toLight = dirs.Count > 0 && dirs[0].sqrMagnitude > 1e-6f ? ((Vector3)dirs[0]).normalized : new Vector3(.4f, .8f, -.45f).normalized;
            float level = cols.Count > 0 ? Mathf.Clamp01(Mathf.Max(cols[0].x, Mathf.Max(cols[0].y, cols[0].z))) : .6f;
            Shader.SetGlobalVector(LightId, new Vector4(toLight.x, toLight.y, toLight.z, Mathf.Lerp(.5f, 1, level)));
            bool high = _applied == FoliageQuality.High;
            _lastLight = new Vector4(toLight.x, toLight.y, toLight.z, Mathf.Lerp(.5f, 1, level));
            Shader.SetGlobalVector(LookId, new Vector4(MotionScale * WindScale, (high ? .6f : .4f) * TranslucencyScale, VariationScale, MotionScale * CurrentScale));
            Shader.SetGlobalFloat(GrassDebugId, GrassDebug ? 1 : 0);
            if (_on || _pathActive) FollowTextures();
            _moss?.UpdateGlobals(_on && MossOn, _applied);
            _lake?.UpdateGlobals(_on && LakeOn, _applied, _moss?.HasWalkField ?? false);
            _pathDetail?.UpdateGlobals(_pathActive);
            DrawPlantShadows();
            if (StateView3D.ClassicCamera is { } camera)
            {
                if (_grass != null && (_on || _grassSolo) && GrassOn) _grass.Draw(camera);
                if ((_on || _vinesActive || _pathActive) && _floraPass != null)
                {
                    _floraPass.BeginFrame(camera);
                    if (_on)
                    {
                        if (CoverOn) _cover?.QueueDraws(_floraPass);
                        if (BushesOn) _bushes?.QueueDraws(_floraPass);
                        if (UnderwaterOn) _underwater?.QueueDraws(_floraPass);
                        if (DetailOn && high) _detail?.QueueDraws(_floraPass);
                        if (CrystalOn) _crystal?.QueueDraws(_floraPass);
                        if (HeroesOn) _heroes?.QueueDraws(_floraPass, camera);
                        if (MoonflowOn) _moonflow?.QueueDraws(_floraPass, camera);
                        if (ForestOn) _forest?.QueueDraws(_floraPass, camera);
                    }
                    if (_vinesActive) _vines?.QueueDraws(_floraPass);
                    if (_pathActive) _jointPlants?.QueueDraws(_floraPass);
                    _floraPass.Submit();
                }
            }
        }

        private static readonly int TexId = Shader.PropertyToID("_Tex");

        /// <summary>
        /// The game's texture animations (lane B19) set a new texture on the game's material; the copy follows. A
        /// renderer's own morph values are in its property block, which the swap keeps.
        /// </summary>
        private void FollowTextures()
        {
            foreach (var kv in _materials)
            {
                if (kv.Value.Look == null || kv.Key == null) continue;
                var t = kv.Key.GetTexture(TexId);
                if (kv.Value.Look.GetTexture(TexId) != t) kv.Value.Look.SetTexture(TexId, t);
            }
            foreach (var kv in _mossMaterials)
            {
                if (kv.Value == null || kv.Key == null) continue;
                var t = kv.Key.GetTexture(TexId);
                if (kv.Value.GetTexture(TexId) != t) kv.Value.SetTexture(TexId, t);
            }
            foreach (var kv in _lakeMaterials)
            {
                if (kv.Value == null || kv.Key == null) continue;
                var t = kv.Key.GetTexture(TexId);
                if (kv.Value.GetTexture(TexId) != t) kv.Value.SetTexture(TexId, t);
            }
            _pathDetail?.FollowTextures();
        }

        private static readonly int GrassDebugId = Shader.PropertyToID("_FoliageGrassDebug");
        /// <summary><c>--foliage-grass-debug</c>: every generated clump drawn, magenta (dev builds).</summary>
        private static readonly bool GrassDebug = BuildFlavor.IsDev && GameSettings.Flag("foliage-grass-debug");

        /// <summary>Whether the generated grass draws (<c>--foliage-grass=off</c> leaves only the game's own plants upgraded).</summary>
        public bool GrassOn = GameSettings.Arg("foliage-grass") != "off";
        /// <summary>Per-layer switches for lane R9 flora (command-line overrides for checks &amp; per-kind cost benchmarks).</summary>
        public bool CoverOn = GameSettings.Arg("flora-cover") != "off" && !GameSettings.Flag("flora-r6-only");
        public bool MossOn = GameSettings.Arg("flora-moss") != "off" && !GameSettings.Flag("flora-r6-only");
        public bool BushesOn = GameSettings.Arg("flora-bushes") != "off" && !GameSettings.Flag("flora-r6-only");
        public bool UnderwaterOn = GameSettings.Arg("flora-underwater") != "off" && !GameSettings.Flag("flora-r6-only");
        public bool DetailOn = GameSettings.Arg("flora-detail") != "off" && !GameSettings.Flag("flora-r6-only");
        /// <summary>Lane B404: the region set's pieces (Macalania's crystal set); <c>--flora-crystal=off</c> for a run.</summary>
        public bool CrystalOn = GameSettings.Arg("flora-crystal") != "off" && !GameSettings.Flag("flora-r6-only");
        /// <summary>Lane B578: the Moonflow's copies of its own plants; <c>--flora-moonflow=off</c> for a run.</summary>
        public bool MoonflowOn = GameSettings.Arg("flora-moonflow") != "off" && !GameSettings.Flag("flora-r6-only");
        /// <summary>Lane B550: the region's hero pieces; <c>--heroes=off</c> for a run, <c>--heroes=a,b</c> for some.</summary>
        public bool HeroesOn = !FloraHeroes.NoneWanted(FloraHeroes.Only) && !GameSettings.Flag("flora-r6-only");
        /// <summary>Lane B549: the forest's plants, light, wood and air (--flora-forest=off hides them).</summary>
        public bool ForestOn = !FloraForest.IsOff(FloraForest.Arg) && !GameSettings.Flag("flora-r6-only");
        /// <summary>
        /// Lane B548: Macalania's frozen lake on its own ice and snow (<c>--flora-lake=off</c> or <c>classic</c> for a run
        /// leaves the game's surfaces; <c>subtle|new|strong|ice|wind|snow|a,b,c</c> set the strengths, see
        /// <see cref="FloraLake"/>).
        /// </summary>
        public bool LakeOn = !FloraLake.IsOff(GameSettings.Arg("flora-lake")) && !GameSettings.Flag("flora-r6-only");
        internal bool _grassSolo;

        /// <summary>Switches lane R9's flora layers live and updates moss material bindings immediately.</summary>
        public void SetFloraLayers(bool cover, bool moss, bool bushes, bool underwater, bool detail)
        {
            CoverOn = cover; MossOn = moss; BushesOn = bushes; UnderwaterOn = underwater; DetailOn = detail;
            if (Ready) Apply(_on, _pathActive);
        }

        /// <summary>A check may still the motion (0) for a still picture with the look's shading only.</summary>
        public float MotionScale = 1;
        /// <summary>Per-feature scales for isolation checks (default 1 = all active).</summary>
        public float WindScale = 1, CurrentScale = 1, TranslucencyScale = 1, VariationScale = 1;

        // ---- lane B83: budgeted multi-frame + worker-thread room set-up -----------------------------------------------

        private const int ProbeSize = 64;
        private static readonly int ColourScaleId = Shader.PropertyToID("_ffx_colour_scale");
        /// <summary>Lane B558: the vertex-light samples per material the lake's warm-ground gate tries.</summary>
        private const int LakeLightSamples = 8;
        /// <summary>Lane B558: <c>--lake-warm-gate=off</c> gives every lake candidate a lake copy (the B548 behaviour, for A/B).</summary>
        internal static readonly bool LegacyLakeGate = string.Equals(GameSettings.Arg("lake-warm-gate"), "off", StringComparison.OrdinalIgnoreCase);
        private const int MaxTexturesPerStrip = 64; // 64 x 64 = 4096 px wide x 64 px tall (1D strip: Y-flip safe!)
        private int _reads;
        private int _setupGen;
        private RoomSetup? _setup;

        private enum SetupPhase
        {
            ExtractParts,
            ProbeTextures,
            SubmitTextureReadback,
            WaitGpuAndFloor,
            WorkerCompute,
            CreateUnityAssets,
            Reveal,
        }

        /// <summary>A part's mesh as the worker reads it: <see cref="FoliageMeshCopy"/> (lane B215).</summary>
        private sealed class ExtractedMesh : FoliageMeshCopy { }

        private struct MaterialInfo
        {
            public string Name;
            public bool IsClassicMap;
            public bool IsWater;
            public bool AlphaTest;
            public float DstBlend;
            public float ZWrite;
            public float Cull;
            public float AlphaThreshold;
            public bool Uv1;
            public Vector4 MaterialColour;
            public Vector4 Emissiveness;
            public int TextureIndex; // -1 none
        }

        /// <summary>
        /// Lane B369 review: whether a map part contributes to room-wide ceiling coverage.
        /// Always excludes sky domes; counts visible parts (including tall multi-level cave shells like mtgz06)
        /// and zone-culled static room geometry (ObjId null or &lt;= 0, like mtgz07's cave sections), while skipping
        /// hidden dynamic/script-toggled objects (ObjId &gt; 0) that may be off-screen debris or cutscene props.
        /// </summary>
        internal static bool CountsTowardCeiling(bool isSky, bool visible, long? objId) =>
            !isSky && (visible || objId == null || objId.Value <= 0);

        private sealed class ExtractedPart
        {
            public Renderer Renderer = null!;
            public Mesh Mesh = null!;
            public ExtractedMesh MeshData = null!;
            public Material[] SharedMaterials = Array.Empty<Material>();
            public int[] MatIndices = Array.Empty<int>();
            public Matrix4x4 ToWorld;
            public float LossyScaleY;
            public float MinY, MaxY;
            public bool IsLevelWater;
            public int Layer;
            public uint RenderingLayers;
            public string RendererName = "";
            public bool Visible;
            public bool IsSky;
            public long? ObjId;
            public int RawIndex;
        }

        private sealed class PartPlan
        {
            public ExtractedPart Part = null!;
            public bool HasPlants, HasMoss, HasPath, HasLake;
            public FoliageKind[] Kinds = Array.Empty<FoliageKind>();
            public Vector4[]? Weights;
            public readonly List<int> PlantSubmeshes = new List<int>();
            public int PlantTriangles;
        }

        private sealed class TextureStrip
        {
            public int StartIndex;
            public int Count;
            public RenderTexture? Rt;
            public Color32[]? Pixels;
            public bool Done;
            public bool HadError;
        }

        private sealed class WorkerOutput
        {
            public FoliageKind[] MatKinds = Array.Empty<FoliageKind>();
            public FoliageMeasures[] MatMeasures = Array.Empty<FoliageMeasures>();
            public float[] MatMinY = Array.Empty<float>();
            public float[] MatMaxY = Array.Empty<float>();
            public bool[] MatNeedsPlantCopy = Array.Empty<bool>();
            public bool[] MatNeedsMossCopy = Array.Empty<bool>();
            // Lane B548: the frozen lake's copies (deep: the lake's own level ice, with cracks seen down into it)
            public bool[] MatNeedsLakeCopy = Array.Empty<bool>();
            public bool[] MatLakeDeep = Array.Empty<bool>();
            public string?[] MatLakeRefusal = Array.Empty<string?>();
            public string? LakeLog;
            public PathKind[] MatPathKinds = Array.Empty<PathKind>();
            public PathReliefMap?[] MatPathReliefs = Array.Empty<PathReliefMap?>();
            public readonly Dictionary<FoliageKind, int> Counts = new Dictionary<FoliageKind, int>();
            public readonly List<PartPlan> PartPlans = new List<PartPlan>();
            public readonly List<(int PartIndex, int Submesh, int MatIndex)> GroundRefs = new List<(int, int, int)>();
            public readonly List<FoliageRules.PlantIsland> PlantIslands = new List<FoliageRules.PlantIsland>();
            public readonly List<Vector3> TreeCanopies = new List<Vector3>();
            public int Plants, PlantTriangles;
            /// <summary>Lane B578: plant islands that took the still-water sway profile (lilies, reeds at the surface).</summary>
            public int StillWaterIslands;
            public bool NaturalRoom;
            public FloraBiome Biome = FloraBiome.Field;
            public float CeilingCoverage;
            public float IndoorFactor;
            // Lane B295: desert room (sand floor, no grassy ground), its sand share of level ground, sand materials
            // refused moss, and whether the room's water was refused seabed plants (enclosed, built water)
            public bool DesertRoom;
            public float SandGroundShare;
            public int SandMossRefused;
            public bool SeaFloraRefused;
            public int NaturalPlantMats, NaturalPlantTris, GroundMatCount;
            public bool[]? RawVisible;
            public bool[]? RawRelevant;
            public int HiddenRelevantCount;
            public List<string>? PlacementLogs;
            public FloraUnderwater.BuiltData? Underwater;
            public FloraBushes.BuiltData? Bushes;
            public FoliageGrass.BuiltData? Grass;
            public FloraGroundCover.BuiltData? Cover;
            public FloraDetail.BuiltData? Detail;
            public FloraVines.ComputedVineData? Vines;
            public FloraJointPlants.ComputedJointData? JointPlants;
            // Lane B404: the general scene classifier's kind per material, the region set's pieces and the vines' restyle
            public SceneKind[]? SceneKinds;
            public FloraMacalania.BuiltData? Crystal;
            public Vector4 VineTint;
            public FloraMacalania.Skin? VineSkin;
            public string? RegionLog;
            // Lane B550: the region's hero pieces this room draws, and the log line saying which and why
            public FloraHeroes.Plan? Heroes;
            // Lane B578: the Moonflow's own plants re-instanced (copies of the room's lilies, blossoms, reeds, bank plants)
            public FloraMoonflow.BuiltData? Moonflow;
            public FloraForest.BuiltData? Forest; // lane B549
        }

        private sealed class RoomSetup
        {
            public readonly int Gen;
            public readonly string Room;
            public readonly FoliageQuality Quality;
            public readonly bool FoliageBuilt;
            public readonly bool PathDetailBuilt;
            public readonly bool VinesBuilt;
            public readonly bool High;
            public readonly float Density;
            public readonly float? WaterLevel;
            public readonly Rect WaterArea;
            public readonly bool MossSupported;
            // lane B548: whether FFXU/Flora/LakeMap runs here (set at the set-up's start, read by the worker)
            public bool LakeSupported;
            // lane B558: the room's _ffx_colour_scale when the worker started (the lake's warm-ground gate)
            public Vector3 ColourScale = Vector3.one;
            public readonly bool HasSky;
            public readonly HashSet<Renderer> SkyRenderers;
            public readonly float WindStrength;
            /// <summary>Lane B404: the region's flora set (Macalania's crystal set), from the room's region and --flora-set.</summary>
            public readonly FloraSet RegionSet;
            /// <summary>Lane B550: the room's hero pieces (none outside a region set) and the text of every piece's mesh.</summary>
            public readonly List<FloraHeroes.Placement> HeroPlacements = new List<FloraHeroes.Placement>();
            public readonly IReadOnlyDictionary<string, string>? HeroMeshTexts;
            public readonly bool[]? SeenVisible;
            public readonly long WallStart;
            public readonly CancellationTokenSource Cts = new CancellationTokenSource();
            public readonly FoliageBudgetSplitter Splitter = new FoliageBudgetSplitter(FoliageBudgetSplitter.DefaultBudgetMs);

            public SetupPhase Phase = SetupPhase.ExtractParts;
            public readonly List<ClassicLibrary.Part> RawParts = new List<ClassicLibrary.Part>();
            public readonly Dictionary<Mesh, ExtractedMesh> MeshCache = new Dictionary<Mesh, ExtractedMesh>();
            public readonly Dictionary<Material, int> MatIndexByRef = new Dictionary<Material, int>();
            public readonly List<Material> Materials = new List<Material>();
            public readonly List<MaterialInfo> MatInfos = new List<MaterialInfo>();
            public readonly Dictionary<Texture, int> TexIndexByRef = new Dictionary<Texture, int>();
            public readonly List<Texture> Textures = new List<Texture>();
            public readonly List<ExtractedPart> Parts = new List<ExtractedPart>();

            // Texture probing (async GPU readback strips or sync fallback)
            public const double AsyncReadbackTimeoutMs = 3000.0;
            public const double AtlasWaitTimeoutMs = 2000.0;
            public bool UseAsyncReadback;
            public int StripCapacity = MaxTexturesPerStrip;
            public bool[]? TexBlitted;
            public readonly List<TextureStrip> Strips = new List<TextureStrip>();
            public Color32[]?[]? FallbackTexels;
            public int StripsDone;
            public bool ReadbackTimedOut;
            public bool SyncFallbackStarted;
            public int ProbeFinishedFrame = -1;

            // Walk mesh floor task
            public bool FloorStarted;
            public Task<RoomMap.WalkGeometry?>? FloorTask;
            public RoomMap.WalkGeometry? Floor;
            public long WaitStartTicks;
            public double FloorMs;

            // Worker computation
            public Task<WorkerOutput>? WorkerTask;
            public WorkerOutput? Output;

            // Main-thread Unity asset creation (staged until atomic reveal)
            public Material?[]? CreatedPlantMats;
            public Material?[]? CreatedMossMats;
            public Material?[]? CreatedPathMats;
            public Material?[]? CreatedLakeMats;
            public readonly List<Swap> StagedSwaps = new List<Swap>();
            public readonly List<Material> OwnedMaterials = new List<Material>();
            public readonly List<Mesh> OwnedMeshes = new List<Mesh>();
            public int AssetStepCount;
            public int PlantMatEnd, MossMatEnd, PathMatEnd, LakeMatEnd, SwapEnd;

            // Timing stats
            public double PendingFrameMs;
            public double MainThreadMs;
            public double MaxFrameMs;
            public string MaxFramePhase = "";
            public string LastAssetTag = "";
            public int Frames;
            public int Reads;

            // Lane B215: where the set-up's time went, for the log line. StepMs: the main thread's ms by step (the
            // begin header, each phase's own work, each asset step by its tag) in first-seen order (StepOrder);
            // SlowFrames: the frames above SlowFrameMs with their phase. Then the worker's wall time and bytes,
            // and the process's bytes and collections from the begin to the reveal. Stopwatch reads only.
            public readonly Dictionary<string, double> StepMs = new Dictionary<string, double>(StringComparer.Ordinal);
            public readonly List<string> StepOrder = new List<string>();
            public readonly List<double> SlowFrames = new List<double>();
            public readonly List<string> SlowFrameTags = new List<string>();
            public const double SlowFrameMs = 4.0;
            public const int MaxSlowFrames = 6;
            public double WorkerMs;
            public long WorkerBytes = Allocation.AllocCounter.Unavailable;
            public long AllocStart = Allocation.AllocCounter.Unavailable, AllocEnd = Allocation.AllocCounter.Unavailable;
            public int Collections, CollectionsEnd;

            // Lane B215: the worker's mesh copies, and the steps during which the garbage collector began a
            // collection (GC.CollectionCount; the Mono player counts every collection).
            public double WorkerMeshReadMs;
            public int Snapshots;
            // The process's bytes allocated while each step ran (AllocCounter is process-wide: a step that ends while the
            // worker runs carries the worker's too, and StepBytesWithWorker names those), the main thread's ms releasing
            // the snapshots, and (with --foliage-gc-watch) the collector's stops from the begin to the reveal.
            public const long MinStepBytes = 64 * 1024;
            public readonly Dictionary<string, long> StepBytes = new Dictionary<string, long>(StringComparer.Ordinal);
            public readonly HashSet<string> StepBytesWithWorker = new HashSet<string>(StringComparer.Ordinal);
            public long AllocMark = Allocation.AllocCounter.Unavailable;
            public volatile bool WorkerRunning;
            public double ReleaseMs;
            public bool GcWatchEnd;
            public int GcPauses, GcOtherStalls;
            public double GcPauseMs, GcLongestMs;
            public int CollectionsAtStep, GcSteps;
            public readonly List<string> GcStepTags = new List<string>();
            public const int MaxGcStepTags = 8;
            // The worker's mesh copies (the room's log line): the first one's ms and the longest one's.
            public double FirstMeshReadMs, LongestMeshReadMs;
            // Dev builds: each set-up frame's ms that no step timed, by the frame's phase ("unattributed" split).
            public const double UntimedPhaseMinMs = 0.05;
            public readonly Dictionary<string, double> UntimedByPhase = new Dictionary<string, double>(StringComparer.Ordinal);
            private readonly List<long> _stepStarts = new List<long>(), _stepEnds = new List<long>();

            /// <summary>
            /// The ms of the frame that began <paramref name="baseMs"/> before <paramref name="frameStart"/> that no
            /// step timed: the frame's length less the union of its steps' spans (a step's parts lie inside it).
            /// </summary>
            public double UntimedThisFrame(double frameMs, long frameStart, double baseMs)
            {
                var starts = _stepStarts.ToArray();
                var ends = _stepEnds.ToArray();
                _stepStarts.Clear();
                _stepEnds.Clear();
                if (starts.Length == 0) return Math.Max(0.0, frameMs);
                Array.Sort(starts);
                Array.Sort(ends);
                long at = frameStart - (long)(baseMs * Stopwatch.Frequency / 1000.0);
                long covered = 0;
                int s = 0, e = 0, open = 0;
                while (s < starts.Length || e < ends.Length)
                {
                    bool endsFirst = e < ends.Length && (s >= starts.Length || ends[e] <= starts[s]);
                    long next = endsFirst ? ends[e] : starts[s];
                    if (open > 0) covered += next - at;
                    at = next;
                    if (endsFirst) { open--; e++; }
                    else { open++; s++; }
                }
                return Math.Max(0.0, frameMs - covered * 1000.0 / Stopwatch.Frequency);
            }

            /// <summary>Main thread. Starts the collector watch (dev builds with <c>--foliage-gc-watch</c> only).</summary>
            public void BeginGcWatch()
            {
                if (GcWatch) Allocation.GcPauseWatch.Start();
            }

            /// <summary>
            /// Main thread. Ends the collector watch and keeps its stops: every set-up that began one ends it here,
            /// revealed or cancelled, so no spinner outlives its set-up.
            /// </summary>
            public void EndGcWatch()
            {
                if (!GcWatch) return;
                var stops = Allocation.GcPauseWatch.Read();
                GcPauses = stops.Pauses;
                GcPauseMs = stops.TotalMs;
                GcLongestMs = stops.LongestMs;
                GcOtherStalls = stops.OtherStalls;
                GcWatchEnd = true;
                Allocation.GcPauseWatch.Stop();
            }

            /// <summary>
            /// Adds the time since <paramref name="fromTicks"/> to <paramref name="step"/>. A step may time its parts
            /// as "<c>step:part</c>": the room's log gives each step its own time (its time less its parts').
            /// </summary>
            public void AddMs(string step, long fromTicks)
            {
                long to = Stopwatch.GetTimestamp();
                if (UntimedSplit) { _stepStarts.Add(fromTicks); _stepEnds.Add(to); }
                double ms = (to - fromTicks) * 1000.0 / Stopwatch.Frequency;
                if (StepMs.TryGetValue(step, out double sum)) StepMs[step] = sum + ms;
                else { StepMs[step] = ms; StepOrder.Add(step); }
                long allocated = Allocation.AllocCounter.TotalBytes();
                if (allocated >= AllocMark)
                {
                    StepBytes.TryGetValue(step, out long sumBytes);
                    StepBytes[step] = sumBytes + (allocated - AllocMark);
                    if (WorkerRunning) StepBytesWithWorker.Add(step);
                }
                AllocMark = allocated;
                int collections = GC.CollectionCount(0);
                if (collections == CollectionsAtStep) return;
                GcSteps++;
                if (GcStepTags.Count < MaxGcStepTags) GcStepTags.Add(step + " " + FormattableString.Invariant($"{ms:F1}"));
                CollectionsAtStep = collections;
            }

            /// <summary>Keeps the <see cref="MaxSlowFrames"/> longest set-up frames above <see cref="SlowFrameMs"/>.</summary>
            public void NoteFrame(double frameMs, string phaseTag, double untimed)
            {
                if (frameMs < SlowFrameMs) return;
                // with what no step timed in it (dev builds), when that is worth a line
                if (untimed >= 0.3) phaseTag += ", " + FormattableString.Invariant($"{untimed:F1}") + " ms outside the steps";
                if (SlowFrames.Count == MaxSlowFrames)
                {
                    int smallest = 0;
                    for (int i = 1; i < SlowFrames.Count; i++) if (SlowFrames[i] < SlowFrames[smallest]) smallest = i;
                    if (SlowFrames[smallest] >= frameMs) return;
                    SlowFrames[smallest] = frameMs;
                    SlowFrameTags[smallest] = phaseTag;
                    return;
                }
                SlowFrames.Add(frameMs);
                SlowFrameTags.Add(phaseTag);
            }
            public RoomSetup(int gen, string room, FoliageQuality quality, bool pathDetailBuilt, bool vinesBuilt,
                float? waterLevel, Rect waterArea, bool mossSupported, bool hasSky, HashSet<Renderer> skyRenderers,
                float windStrength, bool[]? seenVisible)
            {
                Gen = gen;
                Room = room;
                Quality = quality;
                FoliageBuilt = quality != FoliageQuality.Off;
                PathDetailBuilt = pathDetailBuilt;
                VinesBuilt = vinesBuilt;
                High = quality == FoliageQuality.High;
                Density = High ? 120f : 50f;
                WaterLevel = waterLevel;
                WaterArea = waterArea;
                MossSupported = mossSupported;
                HasSky = hasSky;
                SkyRenderers = skyRenderers;
                WindStrength = windStrength;
                RegionSet = FloraRegions.SetFor(room, GameSettings.Arg("flora-set"));
                if (FloraHeroes.SetHasHeroes(RegionSet) || FloraHeroes.DevDir)
                {
                    // lane B550: the room's hero pieces and their meshes' text, read here on the main thread (Resources)
                    var table = FloraHeroes.Load();
                    HeroPlacements.AddRange(FloraHeroes.ForRoom(table, room, FloraHeroes.Only));
                    HeroMeshTexts = table.MeshTexts;
                }
                SeenVisible = seenVisible;
                WallStart = Stopwatch.GetTimestamp();
            }

            public void DisposeStaged(bool keepCommitted)
            {
                try { Cts.Cancel(); } catch (ObjectDisposedException) { }
                Cts.Dispose();
                for (int i = 0; i < Strips.Count; i++)
                {
                    if (Strips[i].Rt != null) { Strips[i].Rt!.Release(); Destroy(Strips[i].Rt); Strips[i].Rt = null; }
                }
                // Mesh snapshots are released on the main thread only (MeshDataArray.Dispose is refused elsewhere):
                // now when no worker is running, else by a later tick once the worker has ended.
                if (WorkerTask == null || WorkerTask.IsCompleted) DisposeSnapshots();
                else if (!PendingSnapshotRelease.Contains(this)) PendingSnapshotRelease.Add(this);
                if (!keepCommitted)
                {
                    for (int i = 0; i < OwnedMaterials.Count; i++) if (OwnedMaterials[i] != null) Destroy(OwnedMaterials[i]);
                    for (int i = 0; i < OwnedMeshes.Count; i++) if (OwnedMeshes[i] != null) Destroy(OwnedMeshes[i]);
                }
                OwnedMaterials.Clear();
                OwnedMeshes.Clear();
                StagedSwaps.Clear();
            }

            /// <summary>Main thread. Releases every mesh snapshot still held, read or not (the worker has ended, or never ran).</summary>
            public void DisposeSnapshots()
            {
                long began = Stopwatch.GetTimestamp();
                foreach (var kv in MeshCache)
                {
                    kv.Value.Release();
                }
                ReleaseMs += (Stopwatch.GetTimestamp() - began) * 1000.0 / Stopwatch.Frequency;
            }

            /// <summary>
            /// Main thread, while the worker runs. Releases the snapshots it has read (each released the frame after
            /// its read, not when the whole worker ends).
            /// </summary>
            public void ReleaseReadSnapshots()
            {
                long began = Stopwatch.GetTimestamp();
                foreach (var kv in MeshCache)
                {
                    if (kv.Value.ByWorker) kv.Value.Release();
                }
                ReleaseMs += (Stopwatch.GetTimestamp() - began) * 1000.0 / Stopwatch.Frequency;
            }
        }

        /// <summary>
        /// Lane B215. Main thread. Releases the mesh snapshots of every cancelled set-up whose worker has ended; the
        /// others stay for a later tick (a worker still reading needs its buffers).
        /// </summary>
        private static void ReleasePendingSnapshots()
        {
            for (int i = PendingSnapshotRelease.Count - 1; i >= 0; i--)
            {
                var setup = PendingSnapshotRelease[i];
                if (setup.WorkerTask != null && !setup.WorkerTask.IsCompleted) continue;
                setup.DisposeSnapshots();
                PendingSnapshotRelease.RemoveAt(i);
            }
        }

        private void CancelSetup()
        {
            _setupGen++;
            if (_setup != null)
            {
                _setup.EndGcWatch();
                _setup.DisposeStaged(keepCommitted: false);
                _setup = null;
            }
        }

        private void BeginRoom(StateView3D world, bool[]? seenVisible = null)
        {
            long frameStart = Stopwatch.GetTimestamp();
            // lane R12 (still air): apply the area's wind profile from the map-family table
            AreaWind = FoliageWindTable.ForRoom(_room);
            WindAngle = AreaWind.Angle;
            WindStrength = AreaWind.Strength;
            WindFlutter = AreaWind.Flutter;
            WindSpeed = AreaWind.Speed;
            if (_applied != FoliageQuality.Off && _shader == null) { Debug.LogWarning("ffx foliage: the FoliageMap shader is missing"); Ready = true; return; }

            var parts = world.MapParts;
            // Water surface scan is trivial (<0.05 ms) and needed immediately by UnderwaterSense.
            WaterLevel = null;
            WaterArea = default;
            _waterLog.Clear();
            var levelWaters = new List<Bounds>();
            for (int i = 0; i < parts.Count; i++)
            {
                var p = parts[i];
                if (p.Renderer == null) continue;
                var shared = p.Renderer.sharedMaterials;
                for (int mIdx = 0; mIdx < shared.Length; mIdx++)
                {
                    var m = shared[mIdx];
                    if (m != null && m.shader != null && m.shader.name == "FFXU/Classic/Water")
                    {
                        var b = p.Renderer.bounds;
                        bool level = FloraUnderwater.IsLevelWaterBounds(b);
                        if (level) levelWaters.Add(b);
                        bool picked = level && (WaterLevel == null || b.max.y > WaterLevel);
                        if (picked) WaterLevel = b.max.y;
                        _waterLog.Add($"water {p.Renderer.name}: y=[{b.min.y:F1},{b.max.y:F1}] x=[{b.min.x:F0},{b.max.x:F0}] z=[{b.min.z:F0},{b.max.z:F0}] level={level}");
                    }
                }
            }
            if (WaterLevel is { } topWater)
            {
                bool first = true;
                float minX = 0, minZ = 0, maxX = 0, maxZ = 0;
                for (int i = 0; i < levelWaters.Count; i++)
                {
                    var b = levelWaters[i];
                    if (Mathf.Abs(b.max.y - topWater) > 5f) continue;
                    if (first) { minX = b.min.x; minZ = b.min.z; maxX = b.max.x; maxZ = b.max.z; first = false; }
                    else { minX = Mathf.Min(minX, b.min.x); minZ = Mathf.Min(minZ, b.min.z); maxX = Mathf.Max(maxX, b.max.x); maxZ = Mathf.Max(maxZ, b.max.z); }
                }
                if (!first) WaterArea = Rect.MinMaxRect(minX, minZ, maxX, maxZ);
            }

            _floraPass ??= new FloraDrawPass();
            _moss ??= new FloraMoss();
            _lake ??= new FloraLake();
            _pathDetail ??= new FloraPathDetail();
            _vines ??= new FloraVines();
            _jointPlants ??= new FloraJointPlants();
            _reads = 0;
            Ready = false;
            SetupMs = MaxSetupFrameMs = ArrivalMs = 0;
            SetupFrames = 0;

            _setupGen++;
            var skySet = new HashSet<Renderer>();
            var skyList = world.SkyRenderers;
            for (int i = 0; i < skyList.Count; i++)
                if (skyList[i] != null) skySet.Add(skyList[i]);
            bool hasSky = skySet.Count > 0;
            RoomHasSky = hasSky;
            RoomCeilingCoverage = 0f;
            RoomIndoorFactor = 0f;
            RoomDesert = false; RoomSandGroundShare = 0f; SandMossRefused = 0; SeaFloraRefused = false;
            JointPlantsComputeMs = 0;
            var setup = new RoomSetup(_setupGen, _room, _applied, _appliedPathBuilt && _pathDetail.Supported, _appliedVinesBuilt,
                WaterLevel, WaterArea, _moss.Supported, hasSky, skySet, AreaWind.Strength, seenVisible);
            setup.LakeSupported = _lake.Supported;
            for (int i = 0; i < parts.Count; i++) setup.RawParts.Add(parts[i]);
            setup.Splitter.Begin(setup.RawParts.Count, idx => ExtractPart(setup, idx));
            _setup = setup;

            // Fold BeginRoom's header cost into Frame 0's budget and max-frame accounting.
            setup.PendingFrameMs = (Stopwatch.GetTimestamp() - frameStart) * 1000.0 / Stopwatch.Frequency;
            setup.AllocMark = Allocation.AllocCounter.TotalBytes();
            setup.BeginGcWatch();
            setup.AddMs("Begin", frameStart);
            setup.AllocStart = Allocation.AllocCounter.TotalBytes();
            setup.Collections = GcCollections();
            setup.CollectionsAtStep = setup.Collections;
            if (setup.RawParts.Count > 0) TryStartFloor(setup);
        }

        // The Mono player's Boehm collector counts every collection here (it has no generations to tell apart).
        private static int GcCollections() => GC.CollectionCount(0);

        private void TryStartFloor(RoomSetup setup)
        {
            if (setup.FloorStarted) return;
            if (GameHost.Instance?.Game is not { } game || GameHost.Instance.View.Current is not { } snap) return;
            if (snap.World.Level != setup.Room) return;
            setup.FloorStarted = true;
            string level = setup.Room;
            int map = snap.World.Map;
            var ct = setup.Cts.Token;
            setup.FloorTask = FrameWorkers.Run(() =>
            {
                long began = Stopwatch.GetTimestamp();
                try
                {
                    ct.ThrowIfCancellationRequested();
                    var data = RoomMap.MapData.Parse(game.ClassicMapGameData(level), map);
                    ct.ThrowIfCancellationRequested();
                    return data?.Walk != null ? RoomMap.WalkGeometry.Build(data.Walk, null, 192) : null;
                }
                finally { setup.FloorMs = (Stopwatch.GetTimestamp() - began) * 1000.0 / Stopwatch.Frequency; }
            }, ct);
        }

        private void StepSetup()
        {
            var setup = _setup;
            if (setup == null) return;
            long frameStart = Stopwatch.GetTimestamp();
            double baseMs = setup.PendingFrameMs;
            setup.PendingFrameMs = 0;
            setup.AllocMark = Allocation.AllocCounter.TotalBytes();
            // lane B141: under a reveal hold nothing of the room is seen, so a frame may take a little more (still spread)
            double budget = _revealHold.Holding ? CoveredBudgetMs : FoliageBudgetSplitter.DefaultBudgetMs;
            double ElapsedMs() => baseMs + (Stopwatch.GetTimestamp() - frameStart) * 1000.0 / Stopwatch.Frequency;

            if (setup.RawParts.Count > 0) TryStartFloor(setup);

            // Advance across phases while within this frame's 2 ms budget (only chain a new phase if < 0.5 ms spent).
            string phaseTag = setup.Phase.ToString();
            for (int guard = 0; guard < 8 && _setup == setup; guard++)
            {
                double spent = ElapsedMs();
                double rem = budget - spent;
                if (guard > 0 && spent >= 0.5) break;

                switch (setup.Phase)
                {
                    case SetupPhase.ExtractParts:
                        phaseTag = "Extract";
                        if (!setup.Splitter.IsDone)
                            setup.Splitter.Step(Math.Max(0.1, rem));
                        if (!setup.Splitter.IsDone) goto DoneFrame;
                        if (setup.Parts.Count == 0)
                        {
                            RecordFrameTime(setup, ElapsedMs(), phaseTag, frameStart, baseMs);
                            CompleteEmptySetup(setup);
                            return;
                        }
                        long probeBegan = Stopwatch.GetTimestamp();
                        BeginTextureProbe(setup);
                        setup.AddMs("Probe:begin", probeBegan);
                        break;

                    case SetupPhase.ProbeTextures:
                        phaseTag = "Probe";
                        if (!setup.Splitter.IsDone)
                            setup.Splitter.Step(Math.Max(0.1, rem));
                        if (!setup.Splitter.IsDone) goto DoneFrame;
                        if (setup.UseAsyncReadback)
                        {
                            // Lane B129: defer AsyncGPUReadback.Request to the frame after the last blit/copy so
                            // OpenGL/Vulkan never flush the render pipeline synchronously on the probe frame.
                            setup.ProbeFinishedFrame = Time.frameCount;
                            setup.Phase = SetupPhase.SubmitTextureReadback;
                            goto DoneFrame;
                        }
                        FinishTextureProbeSubmit(setup);
                        break;

                    case SetupPhase.SubmitTextureReadback:
                        phaseTag = "ProbeReadback";
                        if (Time.frameCount <= setup.ProbeFinishedFrame) goto DoneFrame;
                        FinishTextureProbeSubmit(setup);
                        break;

                    case SetupPhase.WaitGpuAndFloor:
                        phaseTag = "Wait";
                        if (!CheckGpuAndFloorReady(setup)) goto DoneFrame;
                        LaunchWorker(setup);
                        goto DoneFrame;

                    case SetupPhase.WorkerCompute:
                        phaseTag = "Worker";
                        setup.ReleaseReadSnapshots();
                        if (setup.WorkerTask == null || !setup.WorkerTask.IsCompleted) goto DoneFrame;
                        long consumeBegan = Stopwatch.GetTimestamp();
                        if (!ConsumeWorkerResult(setup)) { CompleteEmptySetup(setup); goto DoneFrame; }
                        setup.AddMs("Worker:consume", consumeBegan);
                        break;

                    case SetupPhase.CreateUnityAssets:
                        if (!setup.Splitter.IsDone)
                            setup.Splitter.Step(Math.Max(0.1, rem));
                        phaseTag = setup.LastAssetTag.Length > 0 ? setup.LastAssetTag : "Assets";
                        if (!setup.Splitter.IsDone) goto DoneFrame;
                        setup.Phase = SetupPhase.Reveal;
                        break;

                    case SetupPhase.Reveal:
                        phaseTag = "Reveal";
                        RevealRoom(setup, frameStart, baseMs);
                        return;
                }
            }
        DoneFrame:
            if (_setup == setup)
                RecordFrameTime(setup, ElapsedMs(), phaseTag, frameStart, baseMs);
        }

        private static void RecordFrameTime(RoomSetup setup, double frameMs, string phaseTag, long frameStart, double baseMs)
        {
            setup.Frames++;
            // a collection that began outside the timed steps of this frame belongs to none of them
            setup.CollectionsAtStep = GC.CollectionCount(0);
            setup.MainThreadMs += frameMs;
            if (frameMs > setup.MaxFrameMs) { setup.MaxFrameMs = frameMs; setup.MaxFramePhase = phaseTag; }
            double untimed = UntimedSplit ? setup.UntimedThisFrame(frameMs, frameStart, baseMs) : 0;
            if (untimed >= RoomSetup.UntimedPhaseMinMs)
            {
                setup.UntimedByPhase.TryGetValue(phaseTag, out double sum);
                setup.UntimedByPhase[phaseTag] = sum + untimed;
            }
            setup.NoteFrame(frameMs, phaseTag, untimed);
        }

        private static void ExtractPart(RoomSetup setup, int index)
        {
            long began = Stopwatch.GetTimestamp();
            ExtractPartNow(setup, index);
            setup.AddMs("Extract", began);
        }

        private static void ExtractPartNow(RoomSetup setup, int index)
        {
            var p = setup.RawParts[index];
            var r = p.Renderer;
            if (r == null || p.Mesh == null || !p.Mesh.isReadable) return;

            if (!setup.MeshCache.TryGetValue(p.Mesh, out var meshData))
            {
                long readBegan = Stopwatch.GetTimestamp();
                meshData = new ExtractedMesh();
                // Lane B215: the main thread only takes the snapshot; the worker copies the data (FoliageMeshCopy.Read).
                if (MainThreadMeshRead || !meshData.Take(p.Mesh)) FoliageMeshCopy.ReadOnMainThread(p.Mesh, meshData);
                setup.MeshCache[p.Mesh] = meshData;
                setup.AddMs("Extract:meshRead", readBegan);
            }

            long sharedBegan = Stopwatch.GetTimestamp();
            var shared = r.sharedMaterials;
            setup.AddMs("Extract:shared", sharedBegan);
            var matIndices = new int[shared.Length];
            for (int i = 0; i < shared.Length; i++)
            {
                var m = shared[i];
                if (m == null) { matIndices[i] = -1; continue; }
                if (!setup.MatIndexByRef.TryGetValue(m, out int mi))
                {
                    long materialBegan = Stopwatch.GetTimestamp();
                    mi = setup.Materials.Count;
                    setup.MatIndexByRef[m] = mi;
                    setup.Materials.Add(m);
                    bool isClassicMap = m.shader != null && m.shader.name == "FFXU/Classic/Map";
                    bool isWater = m.shader != null && m.shader.name == "FFXU/Classic/Water";
                    var info = new MaterialInfo { Name = m.name, IsClassicMap = isClassicMap, IsWater = isWater, TextureIndex = -1, MaterialColour = Vector4.one };
                    if (isClassicMap)
                    {
                        info.AlphaTest = m.IsKeywordEnabled("FFX_ALPHA_TEST");
                        info.DstBlend = m.GetFloat("_DstBlend");
                        info.ZWrite = m.GetFloat("_ZWrite");
                        info.Cull = m.GetFloat("_Cull");
                        info.AlphaThreshold = info.AlphaTest ? Mathf.Max(.02f, m.GetFloat("_AlphaThreshold")) : .5f;
                        info.Uv1 = m.IsKeywordEnabled("FFX_UV1");
                        info.MaterialColour = m.HasProperty("_MaterialColour") ? m.GetVector("_MaterialColour") : Vector4.one;
                        info.Emissiveness = m.HasProperty("_Emissiveness") ? m.GetVector("_Emissiveness") : Vector4.zero;
                        var tex = m.HasProperty("_Tex") ? m.GetTexture("_Tex") : null;
                        if (tex != null)
                        {
                            if (!setup.TexIndexByRef.TryGetValue(tex, out int ti))
                            {
                                ti = setup.Textures.Count;
                                setup.TexIndexByRef[tex] = ti;
                                setup.Textures.Add(tex);
                            }
                            info.TextureIndex = ti;
                        }
                    }
                    else
                    {
                        info.AlphaTest = m.IsKeywordEnabled("FFX_ALPHA_TEST");
                        info.DstBlend = m.HasProperty("_DstBlend") ? m.GetFloat("_DstBlend") : 0f;
                        info.ZWrite = m.HasProperty("_ZWrite") ? m.GetFloat("_ZWrite") : 1f;
                    }
                    setup.MatInfos.Add(info);
                    setup.AddMs("Extract:material", materialBegan);
                }
                matIndices[i] = mi;
            }

            long rendererBegan = Stopwatch.GetTimestamp();
            var bounds = r.bounds;
            bool visibleNow = r.enabled && r.gameObject.activeInHierarchy;
            if (!visibleNow && setup.SeenVisible != null && index < setup.SeenVisible.Length && setup.SeenVisible[index])
                visibleNow = true;
            setup.Parts.Add(new ExtractedPart
            {
                Renderer = r,
                Mesh = p.Mesh,
                MeshData = meshData,
                SharedMaterials = shared,
                MatIndices = matIndices,
                ToWorld = r.localToWorldMatrix,
                LossyScaleY = r.transform.lossyScale.y,
                MinY = bounds.min.y,
                MaxY = bounds.max.y,
                IsLevelWater = FloraUnderwater.IsLevelWaterBounds(bounds),
                Layer = r.gameObject.layer,
                RenderingLayers = r.renderingLayerMask,
                RendererName = r.name,
                Visible = visibleNow,
                IsSky = setup.SkyRenderers.Contains(r),
                ObjId = p.Meta.ObjId,
                RawIndex = index,
            });
            setup.AddMs("Extract:renderer", rendererBegan);
        }

        private void BeginTextureProbe(RoomSetup setup)
        {
            int count = setup.Textures.Count;
            if (count == 0)
            {
                setup.WaitStartTicks = Stopwatch.GetTimestamp();
                setup.Phase = SetupPhase.WaitGpuAndFloor;
                return;
            }
            setup.UseAsyncReadback = SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null
                && SystemInfo.supportsAsyncGPUReadback
                && SystemInfo.copyTextureSupport.HasFlag(CopyTextureSupport.Basic);

            if (setup.UseAsyncReadback)
            {
                int stripCap = Math.Min(MaxTexturesPerStrip, Math.Max(1, SystemInfo.maxTextureSize / ProbeSize));
                setup.StripCapacity = stripCap;
                setup.TexBlitted = new bool[count];
                _probe ??= new RenderTexture(ProbeSize, ProbeSize, 0, GraphicsFormat.R8G8B8A8_UNorm)
                    { name = "Foliage probe", hideFlags = HideFlags.HideAndDontSave };
                if (!_probe.IsCreated()) _probe.Create();

                for (int start = 0; start < count; start += stripCap)
                {
                    int batch = Math.Min(stripCap, count - start);
                    var rt = new RenderTexture(batch * ProbeSize, ProbeSize, 0, GraphicsFormat.R8G8B8A8_UNorm)
                        { name = "Foliage probe strip", hideFlags = HideFlags.HideAndDontSave };
                    rt.Create();
                    setup.Strips.Add(new TextureStrip { StartIndex = start, Count = batch, Rt = rt });
                }
                setup.Splitter.Begin(count, idx => BlitTextureToStrip(setup, idx));
            }
            else
            {
                setup.FallbackTexels = new Color32[]?[count];
                setup.Splitter.Begin(count, idx =>
                {
                    long began = Stopwatch.GetTimestamp();
                    var tex = setup.Textures[idx];
                    setup.FallbackTexels![idx] = tex != null ? ReadSmall(tex) : null;
                    setup.Reads++;
                    setup.AddMs("Probe:read", began);
                });
            }
            setup.Phase = SetupPhase.ProbeTextures;
        }

        private void BlitTextureToStrip(RoomSetup setup, int texIdx)
        {
            long began = Stopwatch.GetTimestamp();
            var tex = setup.Textures[texIdx];
            if (tex == null || _probe == null) return;
            int stripIdx = texIdx / setup.StripCapacity;
            int localIdx = texIdx % setup.StripCapacity;
            var strip = setup.Strips[stripIdx];
            if (strip.Rt == null) return;
            var prevActive = RenderTexture.active;
            Graphics.Blit(tex, _probe);
            RenderTexture.active = prevActive;
            Graphics.CopyTexture(_probe, 0, 0, 0, 0, ProbeSize, ProbeSize, strip.Rt, 0, 0, localIdx * ProbeSize, 0);
            if (setup.TexBlitted != null && texIdx < setup.TexBlitted.Length) setup.TexBlitted[texIdx] = true;
            setup.Reads++;
            _reads++;
            setup.AddMs("Probe:blit", began);
        }

        private void FinishTextureProbeSubmit(RoomSetup setup)
        {
            long began = Stopwatch.GetTimestamp();
            if (setup.UseAsyncReadback)
            {
                int gen = setup.Gen;
                for (int i = 0; i < setup.Strips.Count; i++)
                {
                    var strip = setup.Strips[i];
                    var rt = strip.Rt;
                    strip.Rt = null; // owned by callback now so it is never destroyed while GPU readback is in flight
                    if (rt == null) { strip.Done = true; setup.StripsDone++; continue; }
                    AsyncGPUReadback.Request(rt, 0, TextureFormat.RGBA32, req =>
                    {
                        if (rt != null) { rt.Release(); Destroy(rt); }
                        if (gen != _setupGen || _setup != setup || setup.ReadbackTimedOut) return;
                        if (!req.hasError)
                        {
                            var raw = req.GetData<Color32>();
                            var copy = new Color32[raw.Length];
                            raw.CopyTo(copy);
                            strip.Pixels = copy;
                        }
                        else
                        {
                            strip.HadError = true;
                        }
                        strip.Done = true;
                        setup.StripsDone++;
                    });
                }
            }
            setup.AddMs("Probe:readback", began);
            setup.WaitStartTicks = Stopwatch.GetTimestamp();
            setup.Phase = SetupPhase.WaitGpuAndFloor;
        }

        private void BeginSyncFallbackForMissingStrips(RoomSetup setup, string reason)
        {
            setup.ReadbackTimedOut = true;
            setup.UseAsyncReadback = false;
            setup.SyncFallbackStarted = true;
            setup.FallbackTexels ??= new Color32[]?[setup.Textures.Count];
            var missing = new List<int>();
            for (int si = 0; si < setup.Strips.Count; si++)
            {
                var strip = setup.Strips[si];
                if (strip.Done && !strip.HadError && strip.Pixels != null) continue;
                for (int local = 0; local < strip.Count; local++)
                {
                    int idx = strip.StartIndex + local;
                    if (idx < setup.Textures.Count && setup.Textures[idx] != null)
                        missing.Add(idx);
                }
            }
            Debug.LogWarning($"ffx foliage: {setup.Room}: {reason}; falling back to sync read for {missing.Count} texture(s)");
            if (missing.Count > 0)
            {
                setup.Splitter.Begin(missing.Count, k =>
                {
                    int idx = missing[k];
                    var tex = setup.Textures[idx];
                    setup.FallbackTexels![idx] = tex != null ? ReadSmall(tex) : null;
                    setup.Reads++;
                });
                setup.Phase = SetupPhase.ProbeTextures;
            }
        }

        private bool CheckGpuAndFloorReady(RoomSetup setup)
        {
            double waitedMs = (Stopwatch.GetTimestamp() - setup.WaitStartTicks) * 1000.0 / Stopwatch.Frequency;
            if (setup.UseAsyncReadback)
            {
                if (setup.StripsDone < setup.Strips.Count)
                {
                    if (waitedMs < RoomSetup.AsyncReadbackTimeoutMs) return false;
                    BeginSyncFallbackForMissingStrips(setup, $"async texture readback timed out ({setup.StripsDone}/{setup.Strips.Count})");
                    return false;
                }
                if (!setup.SyncFallbackStarted)
                {
                    bool anyError = false;
                    for (int i = 0; i < setup.Strips.Count; i++)
                        if (setup.Strips[i].HadError || setup.Strips[i].Pixels == null) { anyError = true; break; }
                    if (anyError)
                    {
                        BeginSyncFallbackForMissingStrips(setup, "async texture readback reported an error");
                        return false;
                    }
                }
            }
            if (!FloraTextures.IsReady && waitedMs < RoomSetup.AtlasWaitTimeoutMs)
            {
                FloraTextures.StartPrebuild();
                return false;
            }
            if (setup.FloorTask != null)
            {
                if (!setup.FloorTask.IsCompleted) return false;
                if (setup.FloorTask.IsCompletedSuccessfully) setup.Floor = setup.FloorTask.Result;
                else if (setup.FloorTask.IsFaulted)
                    Debug.LogWarning($"ffx foliage: {setup.Room}: the walk mesh could not be read ({setup.FloorTask.Exception?.GetBaseException().Message}); the grass grows unfiltered");
                Floor = setup.Floor;
                return true;
            }
            // Wait briefly for GameHost snapshot level to match world.MapLevel (typically immediate); never stall forever.
            return waitedMs >= 250.0;
        }

        private void LaunchWorker(RoomSetup setup)
        {
            var ct = setup.Cts.Token;
            // lane B558: the room's colour scale (the lake's warm-ground gate reproduces the shader's mask on the worker)
            var scale = Shader.GetGlobalVector(ColourScaleId);
            setup.ColourScale = scale.sqrMagnitude > 1e-8f ? new Vector3(scale.x, scale.y, scale.z) : Vector3.one;
            setup.WorkerTask = FrameWorkers.Run(() =>
            {
                long began = Stopwatch.GetTimestamp();
                long bytes = Allocation.AllocCounter.TotalBytes();
                setup.WorkerRunning = true;
                try
                {
                    // Lane B215: the mesh copies first, on this thread (the main thread releases each snapshot once read)
                    ReadMeshSnapshots(setup, ct);
                    return RunWorker(setup, ct);
                }
                finally
                {
                    setup.WorkerMs = (Stopwatch.GetTimestamp() - began) * 1000.0 / Stopwatch.Frequency;
                    setup.WorkerBytes = Allocation.AllocCounter.Since(bytes);
                    setup.WorkerRunning = false;
                }
            }, ct);
            setup.Phase = SetupPhase.WorkerCompute;
        }

        /// <summary>Lane B215. Worker thread. Copies every mesh snapshot the main thread took (none is released here).</summary>
        private static void ReadMeshSnapshots(RoomSetup setup, CancellationToken ct)
        {
            double ms = 0, longest = 0;
            int count = 0;
            foreach (var kv in setup.MeshCache)
            {
                ct.ThrowIfCancellationRequested();
                if (!kv.Value.HasSnapshot) continue;
                kv.Value.Read();
                if (count == 0) setup.FirstMeshReadMs = kv.Value.ReadMs;
                if (kv.Value.ReadMs > longest) longest = kv.Value.ReadMs;
                ms += kv.Value.ReadMs;
                count++;
            }
            setup.LongestMeshReadMs = longest;
            setup.WorkerMeshReadMs = ms;
            setup.Snapshots = count;
        }

        private static WorkerOutput RunWorker(RoomSetup setup, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            var output = new WorkerOutput();
            int matCount = setup.MatInfos.Count;
            output.MatKinds = new FoliageKind[matCount];
            output.MatMeasures = new FoliageMeasures[matCount];
            output.MatMinY = new float[matCount];
            output.MatMaxY = new float[matCount];
            output.MatNeedsPlantCopy = new bool[matCount];
            output.MatNeedsMossCopy = new bool[matCount];
            output.MatNeedsLakeCopy = new bool[matCount];
            output.MatLakeDeep = new bool[matCount];
            output.MatLakeRefusal = new string?[matCount];
            output.MatPathKinds = new PathKind[matCount];
            output.MatPathReliefs = new PathReliefMap?[matCount];

            // 1. Pre-accumulate mesh shape and world bounds per unique Classic/Map material across all parts.
            var minY = new float[matCount];
            var maxY = new float[matCount];
            var sumX = new float[matCount];
            var sumZ = new float[matCount];
            var verts = new int[matCount];
            var matVisible = new bool[matCount];
            for (int i = 0; i < matCount; i++) { minY[i] = float.PositiveInfinity; maxY[i] = float.NegativeInfinity; }

            for (int pi = 0; pi < setup.Parts.Count; pi++)
            {
                ct.ThrowIfCancellationRequested();
                var p = setup.Parts[pi];
                var md = p.MeshData;
                var toWorld = p.ToWorld;
                float shapeScale = p.LossyScaleY * .1f;
                int subCount = Math.Min(md.SubmeshTris.Length, p.MatIndices.Length);
                for (int s = 0; s < subCount; s++)
                {
                    int mi = p.MatIndices[s];
                    if (mi < 0 || !setup.MatInfos[mi].IsClassicMap) continue;
                    if (p.Visible || LegacyPlacement) matVisible[mi] = true;
                    var tris = md.SubmeshTris[s];
                    FoliageRules.MeasureShape(md.Vertices, tris, shapeScale, ref output.MatMeasures[mi]);
                    for (int k = 0; k < tris.Length; k++)
                    {
                        var wp = toWorld.MultiplyPoint3x4(md.Vertices[tris[k]]);
                        if (wp.y < minY[mi]) minY[mi] = wp.y;
                        if (wp.y > maxY[mi]) maxY[mi] = wp.y;
                        sumX[mi] += wp.x; sumZ[mi] += wp.z; verts[mi]++;
                    }
                }
            }

            // 2. Measure textures (extract each 64x64 tile from completed 1D strips and any sync fallback array) and classify.
            int texCount = setup.Textures.Count;
            var tileCache = new Color32[]?[texCount];
            for (int si = 0; si < setup.Strips.Count; si++)
            {
                var strip = setup.Strips[si];
                if (!strip.Done || strip.HadError || strip.Pixels == null) continue;
                int stripW = strip.Count * ProbeSize;
                if (strip.Pixels.Length < stripW * ProbeSize) continue;
                for (int local = 0; local < strip.Count; local++)
                {
                    int idx = strip.StartIndex + local;
                    if (setup.TexBlitted != null && idx < setup.TexBlitted.Length && !setup.TexBlitted[idx]) continue;
                    var tile = new Color32[ProbeSize * ProbeSize];
                    int xOff = local * ProbeSize;
                    // Empirical Vulkan/GL check (FoliageSelfTest ProbeReadbackCheck): AsyncGPUReadback of Graphics.Blit
                    // strips returns v=0 at row 0 on both Vulkan and OpenGL, matching ReadPixels without Y-flip.
                    for (int y = 0; y < ProbeSize; y++)
                        Array.Copy(strip.Pixels, y * stripW + xOff, tile, y * ProbeSize, ProbeSize);
                    tileCache[idx] = tile;
                }
            }
            if (setup.FallbackTexels != null)
            {
                for (int i = 0; i < texCount && i < setup.FallbackTexels.Length; i++)
                    if (setup.FallbackTexels[i] != null) tileCache[i] = setup.FallbackTexels[i];
            }

            int naturalPlantTris = 0, naturalPlantMats = 0, groundMatCount = 0;
            int totalPlantTris = 0, plantMatCount = 0, tallPlantMatCount = 0;
            int biomeLeafTris = 0, biomeGrassTris = 0, biomeGroundTris = 0, biomeTallLeafMats = 0, biomeTallLeafTris = 0;
            float levelArea = 0f, sandLevelArea = 0f;
            var plantMatIndices = new HashSet<int>();
            var placementLogs = PlacementLog ? new List<string>() : null;
            for (int mi = 0; mi < matCount; mi++)
            {
                ct.ThrowIfCancellationRequested();
                var info = setup.MatInfos[mi];
                if (!info.IsClassicMap) continue;
                ref var x = ref output.MatMeasures[mi];
                if (verts[mi] > 0)
                {
                    output.MatMinY[mi] = minY[mi];
                    output.MatMaxY[mi] = maxY[mi];
                    var avgXZ = new Vector2(sumX[mi] / verts[mi], sumZ[mi] / verts[mi]);
                    x.UnderWater = setup.WaterLevel is { } w && maxY[mi] < w + 2f && minY[mi] < w - 2f && setup.WaterArea.Contains(avgXZ);
                }
                bool blend = info.DstBlend > .5f;
                bool depth = info.ZWrite > .5f;
                x.Cut = info.AlphaTest || (blend && depth);
                x.TwoSided = info.Cull < .5f;
                if (info.TextureIndex >= 0 && info.TextureIndex < tileCache.Length && tileCache[info.TextureIndex] is { } texels)
                    FoliageRules.MeasureTexture(texels, ProbeSize, info.AlphaThreshold, ref x);
                if (LegacyPlacement)
                {
                    x.AxisStructure = 0f; x.MirrorSymmetry = 0f;
                    x.TextureMeasured = false; x.CyanShare = 0f; x.DarkCreviceShare = 0f;
                }
                var kind = FoliageRules.Classify(x);
                output.MatKinds[mi] = kind;
                // Lane B295: the room's level opaque ground and how much of it is sand (desert rooms); sky domes and
                // backdrop cylinders (taller than 700 units) and water are not ground
                if (!LegacyB295 && kind == FoliageKind.None && matVisible[mi] && !x.Cut && !info.IsWater && info.DstBlend <= .5f
                    && output.MatMaxY[mi] - output.MatMinY[mi] <= 700f)
                {
                    levelArea += x.LevelArea;
                    if (FoliageRules.IsSandSurface(x)) sandLevelArea += x.LevelArea;
                }
                if (placementLogs != null && !x.Cut && x.YellowGreenShare > FoliageRules.GroundGreenish && x.GreenShare > FoliageRules.GroundGreen
                    && x.Saturation > FoliageRules.GroundSaturation && x.UprightShare < FoliageRules.GroundMaxUpright)
                {
                    placementLogs.Add($"ffx flora place: {setup.Room} ground mat {info.Name}: kind={kind} tris={x.Triangles} g={x.GreenShare:F2} yg={x.YellowGreenShare:F2} veg={x.VegGreenShare:F2} cy={x.CyanShare:F2} crk={x.DarkCreviceShare:F3} p10r={x.DarkTailRatio:F2} rd50={x.DeepDarkShare:F3} grain={x.FineGrain:F3} sat={x.Saturation:F2} up={x.UprightShare:F2} ax={x.AxisStructure:F2} sym={x.MirrorSymmetry:F2} y=[{output.MatMinY[mi]:F1},{output.MatMaxY[mi]:F1}]");
                }
                if (kind is FoliageKind.Leaf or FoliageKind.Grass or FoliageKind.Frond or FoliageKind.SeaPlant)
                {
                    if (setup.FoliageBuilt) output.MatNeedsPlantCopy[mi] = true;
                    plantMatIndices.Add(mi);
                    // lane B100: count natural green foliage (Leaf + Grass) on visible parts for the natural-room / town gate,
                    // never dry thatch fronds or coral
                    bool naturalPlant = LegacyPlacement || (kind is FoliageKind.Leaf or FoliageKind.Grass);
                    if (naturalPlant && matVisible[mi])
                    {
                        naturalPlantMats++;
                        naturalPlantTris += x.Triangles;
                    }
                    if (kind == FoliageKind.Leaf)
                    {
                        biomeLeafTris += x.Triangles;
                        if (!x.UnderWater && (output.MatMaxY[mi] - output.MatMinY[mi]) >= 38f)
                        {
                            biomeTallLeafMats++;
                            biomeTallLeafTris += x.Triangles;
                        }
                    }
                    else if (kind == FoliageKind.Grass)
                    {
                        biomeGrassTris += x.Triangles;
                    }
                    plantMatCount++;
                    totalPlantTris += x.Triangles;
                    if (!x.UnderWater && (kind == FoliageKind.Leaf || kind == FoliageKind.Frond) && (output.MatMaxY[mi] - output.MatMinY[mi]) >= 38f)
                        tallPlantMatCount++;
                }
                else if (kind == FoliageKind.Ground)
                {
                    biomeGroundTris += x.Triangles;
                    if (matVisible[mi]) groundMatCount++;
                }
            }

            // 2a. Lane R12/B113/B199: compute geometric ceiling coverage & indoor factor before naturalRoom / moss / ground
            // grass so enclosed indoor rooms (even in an outdoor map family like lchb13/guad06) never grow outdoor grass or moss.
            var floor = setup.Floor;
            if (setup.FoliageBuilt || setup.PathDetailBuilt)
            {
                if (floor != null && floor.FloorVertices.Length > 0)
                {
                    var walkCells = PathPavingRules.BuildWalkCellMap(floor.FloorVertices);
                    if (walkCells.Count > 0)
                    {
                        var covered = new HashSet<(int, int)>();
                        for (int pi = 0; pi < setup.Parts.Count && covered.Count < walkCells.Count; pi++)
                        {
                            ct.ThrowIfCancellationRequested();
                            var p = setup.Parts[pi];
                            // Lane B369: skip sky domes and hidden dynamic/script objects (ObjId > 0); keep visible
                            // tall multi-level cave shells (mtgz06, 518-663 u) and zone-culled static room sections
                            // (mtgz07, ObjId 0) whose per-triangle height above walk cells is bounded by MarkCeilingTriangles.
                            if (!CountsTowardCeiling(p.IsSky, p.Visible, p.ObjId)) continue;
                            var md = p.MeshData;
                            int limit = Math.Min(md.SubmeshTris.Length, p.MatIndices.Length);
                            for (int s = 0; s < limit && covered.Count < walkCells.Count; s++)
                            {
                                int mi = p.MatIndices[s];
                                if (mi < 0) continue;
                                var info = setup.MatInfos[mi];
                                if (!info.IsClassicMap || info.AlphaTest || info.DstBlend > .5f || info.ZWrite < .5f) continue;
                                if (output.MatMeasures[mi].Water || output.MatMeasures[mi].Cut) continue;
                                PathPavingRules.MarkCeilingTriangles(md.Vertices, md.SubmeshTris[s], p.ToWorld, walkCells, covered);
                            }
                        }
                        output.CeilingCoverage = covered.Count / (float)walkCells.Count;
                    }
                }
                output.IndoorFactor = PathPavingRules.ComputeIndoorFactor(setup.HasSky, output.CeilingCoverage);
            }
            bool indoorRoom = !LegacyPlacement && FloraBiomeRules.IsIndoorRoom(setup.WindStrength, output.IndoorFactor);
            if (indoorRoom)
            {
                groundMatCount = 0;
                biomeGroundTris = 0;
            }

            // Lane B295: a desert (level ground mostly sand, no grassy ground) is never natural, whatever palms it has
            bool desertRoom = !LegacyPlacement && !LegacyB295 && FloraBiomeRules.IsDesertRoom(sandLevelArea, levelArea, groundMatCount);
            bool naturalRoom = LegacyPlacement
                ? (naturalPlantTris >= 1500 || groundMatCount > 0)
                : (!indoorRoom && !desertRoom && FloraMoss.IsNaturalRoom(naturalPlantMats, naturalPlantTris, groundMatCount));
            output.NaturalRoom = naturalRoom;
            output.DesertRoom = desertRoom;
            output.SandGroundShare = levelArea > 0f ? sandLevelArea / levelArea : 0f;
            output.Biome = LegacyBiome
                ? FloraBiome.Forest
                : FloraBiomeRules.Classify(new FloraBiomeSignals
                {
                    WindStrength = setup.WindStrength,
                    HasWater = setup.WaterLevel != null,
                    LeafTris = biomeLeafTris,
                    GrassTris = biomeGrassTris,
                    GroundTris = biomeGroundTris,
                    TallLeafMats = biomeTallLeafMats,
                    TallLeafTris = biomeTallLeafTris,
                });
            // Lane B578: the Moonflow takes the open-field rules (no generated ferns: the owner found them foreign there)
            if (!LegacyBiome && setup.RegionSet == FloraSet.Moonflow) output.Biome = FloraBiome.Field;
            output.NaturalPlantMats = naturalPlantMats;
            output.NaturalPlantTris = naturalPlantTris;
            output.GroundMatCount = groundMatCount;
            output.PlacementLogs = placementLogs;

            bool allowMoss = setup.FoliageBuilt && setup.MossSupported && naturalRoom
                && FloraMoss.RoomWetness(setup.WaterLevel != null, naturalPlantMats, naturalPlantTris, groundMatCount) > 0f;
            if (allowMoss)
            {
                for (int mi = 0; mi < matCount; mi++)
                {
                    var info = setup.MatInfos[mi];
                    if (!info.IsClassicMap || output.MatKinds[mi] != FoliageKind.None) continue;
                    // Lane B295: sand (dunes, beaches, sand paths) never takes moss, in shade or in sun
                    bool refuseSand = !LegacyPlacement && !LegacyB295;
                    float matHeight = output.MatMaxY[mi] - output.MatMinY[mi];
                    if (FloraMoss.IsCandidate(output.MatMeasures[mi], info.DstBlend, info.ZWrite, info.Emissiveness, matHeight, refuseSand))
                        output.MatNeedsMossCopy[mi] = true;
                    else if (refuseSand && FloraMoss.IsCandidate(output.MatMeasures[mi], info.DstBlend, info.ZWrite, info.Emissiveness, matHeight, false))
                        output.SandMossRefused++;
                }
            }

            // 2b. Lane R12/B113 (paving with depth): classify walk-touching stone/overgrown paths and compute CPU relief maps off-thread.
            if (setup.PathDetailBuilt)
            {
                var pathCandidate = new bool[matCount];
                int candCount = 0;
                for (int mi = 0; mi < matCount; mi++)
                {
                    var info = setup.MatInfos[mi];
                    if (!info.IsClassicMap || info.DstBlend > .5f || info.ZWrite < .5f) continue;
                    if (info.TextureIndex < 0 || info.TextureIndex >= tileCache.Length || tileCache[info.TextureIndex] == null) continue;
                    ref var x = ref output.MatMeasures[mi];
                    if (x.Cut || x.Water || x.Triangles < 10) continue;
                    if (x.UprightShare >= PathPavingRules.MaxUpright) continue;
                    if (output.MatMaxY[mi] - output.MatMinY[mi] > PathPavingRules.MaxHeightWorld) continue;
                    pathCandidate[mi] = true;
                    candCount++;
                }

                if (candCount > 0)
                {
                    var walkOn = new int[matCount];
                    var walkTot = new int[matCount];
                    // Level area on the walk mesh (world units²): a share alone let a prop's top through
                    var walkArea = new float[matCount];
                    if (floor != null)
                    {
                        var r = floor.FieldRect;
                        for (int pi = 0; pi < setup.Parts.Count; pi++)
                        {
                            ct.ThrowIfCancellationRequested();
                            var p = setup.Parts[pi];
                            var md = p.MeshData;
                            var toWorld = p.ToWorld;
                            int limit = Math.Min(md.SubmeshTris.Length, p.MatIndices.Length);
                            for (int s = 0; s < limit; s++)
                            {
                                int mi = p.MatIndices[s];
                                if (mi < 0 || !pathCandidate[mi]) continue;
                                var tris = md.SubmeshTris[s];
                                for (int t = 0; t + 2 < tris.Length; t += 3)
                                {
                                    var va = toWorld.MultiplyPoint3x4(md.Vertices[tris[t]]);
                                    var vb = toWorld.MultiplyPoint3x4(md.Vertices[tris[t + 1]]);
                                    var vc = toWorld.MultiplyPoint3x4(md.Vertices[tris[t + 2]]);
                                    var cross = Vector3.Cross(vb - va, vc - va);
                                    float mag = cross.magnitude;
                                    if (mag < 1e-4f || Mathf.Abs(cross.y) / mag < .55f) continue;
                                    walkTot[mi]++;
                                    var ctr = (va + vb + vc) * (1f / 3f);
                                    var f = floor.SampleField(ctr.x, ctr.z);
                                    float dx = Mathf.Max(0f, Mathf.Max(r.x - ctr.x, ctr.x - (r.x + r.z)));
                                    float dz = Mathf.Max(0f, Mathf.Max(r.y - ctr.z, ctr.z - (r.y + r.w)));
                                    float away = f.x + Mathf.Sqrt(dx * dx + dz * dz);
                                    if (away <= 24f && Mathf.Abs(ctr.y - f.y) <= 14f)
                                    {
                                        walkOn[mi]++;
                                        walkArea[mi] += mag * .5f;
                                    }
                                }
                            }
                        }
                    }

                    for (int mi = 0; mi < matCount; mi++)
                    {
                        ct.ThrowIfCancellationRequested();
                        if (!pathCandidate[mi]) continue;
                        var info = setup.MatInfos[mi];
                        var texels = tileCache[info.TextureIndex]!;
                        bool emissive = Mathf.Max(info.Emissiveness.x, Mathf.Max(info.Emissiveness.y, info.Emissiveness.z)) > .25f;
                        float walkShare = floor == null ? -1f : (walkTot[mi] > 0 ? walkOn[mi] / (float)walkTot[mi] : 0f);
                        float walkAreaM2 = floor == null ? -1f
                            : walkArea[mi] / (FoliageGrass.UnitsPerMetre * FoliageGrass.UnitsPerMetre);
                        var ptm = PathPavingRules.MeasureTexture(texels, ProbeSize);
                        var pKind = PathPavingRules.Classify(output.MatMeasures[mi], ptm, true, emissive,
                            output.MatMaxY[mi] - output.MatMinY[mi], walkShare, walkAreaM2);
                        if (pKind != PathKind.None)
                        {
                            output.MatPathKinds[mi] = pKind;
                            output.MatPathReliefs[mi] = PathRelief.Analyze(texels, ProbeSize);
                        }
                    }
                }
            }

            // 3. Per-part plans, plant vertex bend weights + islands, ground sources, underwater, fallen-leaf, vine & path-joint inputs.
            var groundSources = new List<FoliageGrass.ExtractedGround>();
            // Lane B295: no seabed plants in water inside an enclosed, built place (Via Purifico, Baaj's halls)
            bool seaFlora = LegacyPlacement || LegacyB295 || FloraBiomeRules.AllowsSeaFlora(setup.WindStrength, output.IndoorFactor, setup.HasSky);
            output.SeaFloraRefused = setup.FoliageBuilt && setup.WaterLevel != null && !seaFlora;
            var seabedParts = setup.FoliageBuilt && setup.WaterLevel != null && seaFlora
                ? new List<FloraUnderwater.ExtractedSeabedPart>() : null;
            var leafParts = setup.FoliageBuilt && setup.High ? new List<FloraDetail.ExtractedLeafPart>() : null;
            var vineParts = setup.VinesBuilt ? new List<FloraVines.ExtractedVinePart>() : null;
            float jointDensityScale = LegacyJoints ? 1f : PathPavingRules.ComputeJointPlantDensityScale(naturalRoom, output.IndoorFactor);
            var pathSources = setup.PathDetailBuilt && jointDensityScale > 0f ? new List<FloraJointPlants.ExtractedPathSource>() : null;
            // Lane B578: the Moonflow re-instances its own plants (not indoors, not in the field-only look)
            var moonflowDonors = setup.FoliageBuilt && setup.RegionSet == FloraSet.Moonflow && !indoorRoom && floor != null
                && FloraMoonflow.Look != FloraMoonflow.MoonflowLook.Field ? new List<FloraMoonflow.Donor>() : null;

            for (int pi = 0; pi < setup.Parts.Count; pi++)
            {
                ct.ThrowIfCancellationRequested();
                var p = setup.Parts[pi];
                var md = p.MeshData;
                int subCount = md.SubmeshTris.Length;
                var kinds = new FoliageKind[subCount];
                var texMeans = new Vector4[subCount];
                bool hasPlants = false, hasMoss = false, hasPath = false;

                for (int i = 0; i < p.MatIndices.Length; i++)
                {
                    int mi = p.MatIndices[i];
                    if (mi < 0) continue;
                    var kind = output.MatKinds[mi];
                    if (setup.FoliageBuilt && !indoorRoom && kind == FoliageKind.Ground && i < subCount && (p.Visible || LegacyPlacement))
                    {
                        output.GroundRefs.Add((pi, i, mi));
                        var info = setup.MatInfos[mi];
                        var uvs = info.Uv1 && md.Uv1.Length == md.Vertices.Length ? md.Uv1 : md.Uv0;
                        groundSources.Add(new FoliageGrass.ExtractedGround
                        {
                            MaterialIndex = mi,
                            RendererName = p.RendererName,
                            Submesh = i,
                            Layer = p.Layer,
                            RenderingLayers = p.RenderingLayers,
                            Vertices = md.Vertices,
                            Normals = md.Normals,
                            Uvs = uvs,
                            Colours = md.Colours,
                            Triangles = md.SubmeshTris[i],
                            LocalToWorld = p.ToWorld,
                        });
                    }
                    if (output.MatNeedsPlantCopy[mi])
                    {
                        if (i < subCount)
                        {
                            kinds[i] = kind;
                            var meas = output.MatMeasures[mi];
                            var mc = setup.MatInfos[mi].MaterialColour;
                            texMeans[i] = new Vector4(Mathf.Max(.08f, meas.MeanR * mc.x), Mathf.Max(.10f, meas.MeanG * mc.y), Mathf.Max(.06f, meas.MeanB * mc.z), 1f);
                        }
                        output.Counts[kind] = output.Counts.TryGetValue(kind, out int n) ? n + 1 : 1;
                        hasPlants = true;
                    }
                    if (output.MatNeedsMossCopy[mi])
                    {
                        hasMoss = true;
                    }
                    if (output.MatPathKinds[mi] != PathKind.None)
                    {
                        hasPath = true;
                        if (pathSources != null && i < subCount && output.MatPathReliefs[mi] is { } relief)
                        {
                            var info = setup.MatInfos[mi];
                            var uvs = info.Uv1 && md.Uv1.Length == md.Vertices.Length ? md.Uv1 : md.Uv0;
                            pathSources.Add(new FloraJointPlants.ExtractedPathSource
                            {
                                MaterialIndex = mi,
                                Verts = md.Vertices,
                                Norms = md.Normals,
                                Uvs = uvs,
                                Cols = md.Colours,
                                Tris = md.SubmeshTris[i],
                                ToWorld = p.ToWorld,
                                Kind = output.MatPathKinds[mi],
                                Relief = relief,
                            });
                        }
                    }
                }

                if (hasPlants || hasMoss || hasPath)
                {
                    var plan = new PartPlan { Part = p, HasPlants = hasPlants, HasMoss = hasMoss, HasPath = hasPath, Kinds = kinds };
                    if (hasPlants)
                    {
                        int vCount = md.Vertices.Length;
                        var weights = new Vector4[vCount];
                        var partBuf = new Vector4[vCount];
                        bool hasCols = md.Colours.Length == vCount;
                        for (int s = 0; s < subCount && s < kinds.Length; s++)
                        {
                            if (kinds[s] is not (FoliageKind.Leaf or FoliageKind.Grass or FoliageKind.Frond or FoliageKind.SeaPlant)) continue;
                            var tris = md.SubmeshTris[s];
                            Array.Clear(partBuf, 0, partBuf.Length);
                            output.StillWaterIslands += FoliageRules.Weights(md.Vertices, tris, kinds[s], p.LossyScaleY, partBuf,
                                p.Visible || LegacyPlacement ? output.PlantIslands : null,
                                p.ToWorld, hasCols ? md.Colours : null, texMeans[s], setup.WaterLevel, setup.WaterArea);
                            // lane B578: the Moonflow's own small plants, the donors its copies are made from
                            if (moonflowDonors != null && p.Visible && s < p.MatIndices.Length && p.MatIndices[s] >= 0)
                                FloraMoonflow.CollectDonors(md.Vertices, md.Normals, md.Uv0, md.Uv1, hasCols ? md.Colours : null, tris,
                                    partBuf, p.ToWorld, p.MatIndices[s], kinds[s], setup.WaterLevel, setup.WaterArea, moonflowDonors);
                            for (int k = 0; k < tris.Length; k++) weights[tris[k]] = partBuf[tris[k]];
                            plan.PlantSubmeshes.Add(s);
                            plan.PlantTriangles += tris.Length / 3;
                        }
                        plan.Weights = weights;
                        output.Plants++;
                        output.PlantTriangles += plan.PlantTriangles;
                    }
                    output.PartPlans.Add(plan);
                }

                // Collect opaque Classic/Map submeshes for underwater seabed, fallen leaves, and hanging/climbing vines.
                if (seabedParts != null || leafParts != null || vineParts != null)
                {
                    int limit = Math.Min(subCount, p.MatIndices.Length);
                    List<(int[] Tris, Vector4 MatCol)>? seaSubs = seabedParts != null ? new List<(int[], Vector4)>() : null;
                    List<(int[] Tris, Vector4 MatCol, int MatIdx)>? leafSubs = leafParts != null ? new List<(int[], Vector4, int)>() : null;
                    List<FloraVines.ExtractedSubmesh>? vineSubs = vineParts != null ? new List<FloraVines.ExtractedSubmesh>() : null;
                    for (int s = 0; s < limit; s++)
                    {
                        int mi = p.MatIndices[s];
                        if (mi < 0) continue;
                        var info = setup.MatInfos[mi];
                        if (!info.IsClassicMap) continue;
                        var mk = output.MatKinds[mi];
                        bool isOpaque = !info.AlphaTest && info.DstBlend < .5f && info.ZWrite > .5f;
                        if (isOpaque)
                        {
                            seaSubs?.Add((md.SubmeshTris[s], info.MaterialColour));
                            leafSubs?.Add((md.SubmeshTris[s], info.MaterialColour, mi));
                            vineSubs?.Add(new FloraVines.ExtractedSubmesh { Tris = md.SubmeshTris[s], IsFoliage = false, MaterialColour = info.MaterialColour });
                        }
                        else if (vineSubs != null && (mk == FoliageKind.Leaf || mk == FoliageKind.Frond))
                        {
                            vineSubs.Add(new FloraVines.ExtractedSubmesh { Tris = md.SubmeshTris[s], IsFoliage = true, MaterialColour = info.MaterialColour });
                        }
                    }
                    if (seabedParts != null)
                    {
                        seabedParts.Add(new FloraUnderwater.ExtractedSeabedPart
                        {
                            Verts = md.Vertices,
                            Norms = md.Normals,
                            Cols = md.Colours,
                            OpaqueSubmeshes = seaSubs!,
                            ToWorld = p.ToWorld,
                            MinY = p.MinY,
                            MaxY = p.MaxY,
                        });
                    }
                    if (leafParts != null && leafSubs!.Count > 0 && (p.Visible || LegacyPlacement))
                    {
                        leafParts.Add(new FloraDetail.ExtractedLeafPart
                        {
                            Verts = md.Vertices,
                            Norms = md.Normals,
                            Cols = md.Colours,
                            OpaqueSubmeshes = leafSubs,
                            ToWorld = p.ToWorld,
                        });
                    }
                    if (vineParts != null && vineSubs!.Count > 0)
                    {
                        vineParts.Add(new FloraVines.ExtractedVinePart
                        {
                            Verts = md.Vertices,
                            Norms = md.Normals,
                            Cols = md.Colours,
                            Submeshes = vineSubs,
                            ToWorld = p.ToWorld,
                            MinY = p.MinY,
                            MaxY = p.MaxY,
                        });
                    }
                }
            }

            // 4. Tall tree canopy footprints for fallen leaves.
            for (int i = 0; i < output.PlantIslands.Count; i++)
            {
                var isl = output.PlantIslands[i];
                if (!isl.UnderWater && (isl.Kind == FoliageKind.Leaf || isl.Kind == FoliageKind.Frond) && isl.HeightWorld >= 38f)
                    output.TreeCanopies.Add(isl.Middle);
            }

            // 5. Underwater flora (when room has level water surfaces: test each seabed point against actual water triangles).
            ct.ThrowIfCancellationRequested();
            if (setup.WaterLevel is { } wl && seabedParts != null)
            {
                var waterSurface = new FloraUnderwater.WaterSurface();
                for (int pi = 0; pi < setup.Parts.Count; pi++)
                {
                    var wp = setup.Parts[pi];
                    if (!wp.IsLevelWater) continue;
                    var wmd = wp.MeshData;
                    int limit = Math.Min(wmd.SubmeshTris.Length, wp.MatIndices.Length);
                    for (int s = 0; s < limit; s++)
                    {
                        int mi = wp.MatIndices[s];
                        if (mi >= 0 && setup.MatInfos[mi].IsWater)
                            waterSurface.AddMesh(wmd.Vertices, wmd.SubmeshTris[s], wp.ToWorld);
                    }
                }
                if (waterSurface.HasTriangles)
                    output.Underwater = FloraUnderwater.ComputeData(seabedParts, wl, setup.WaterArea, setup.High, waterSurface);
            }

            // 6. Wall edge map (when room has grassy ground) and solid ground support (for grounded bushes/ferns).
            ct.ThrowIfCancellationRequested();
            FloraEdgeMap? edges = setup.FoliageBuilt && groundSources.Count > 0 ? new FloraEdgeMap(floor) : null;
            FloraGroundSupport? support = setup.FoliageBuilt && !LegacyPlacement && naturalRoom && output.PlantIslands.Count > 0
                ? new FloraGroundSupport() : null;
            if (edges != null || support != null)
            {
                for (int pi = 0; pi < setup.Parts.Count; pi++)
                {
                    ct.ThrowIfCancellationRequested();
                    var p = setup.Parts[pi];
                    if (!p.Visible && !LegacyPlacement) continue;
                    var md = p.MeshData;
                    var norms = md.Normals.Length == md.Vertices.Length ? md.Normals : null;
                    int limit = Math.Min(md.SubmeshTris.Length, p.MatIndices.Length);
                    for (int s = 0; s < limit; s++)
                    {
                        int mi = p.MatIndices[s];
                        if (mi < 0) continue;
                        var info = setup.MatInfos[mi];
                        if (info.AlphaTest || info.DstBlend > .5f) continue;
                        if (edges != null) edges.AddWalls(md.Vertices, md.SubmeshTris[s], p.ToWorld);
                        if (support != null && info.IsClassicMap && info.ZWrite >= .5f)
                            support.AddTriangles(md.Vertices, norms, md.SubmeshTris[s], p.ToWorld);
                    }
                }
            }

            // Lane B578: the Moonflow's copies need only the donors, the floor and the ground support (all read-only from
            // here), so they build on a second frame worker beside steps 7-8 and are joined at step 9
            SideWork<FloraMoonflow.BuiltData>? moonflowWork = null;
            if (moonflowDonors != null && moonflowDonors.Count > 0 && floor != null)
            {
                var mfFloor = floor;
                var mfSupport = support;
                moonflowWork = new SideWork<FloraMoonflow.BuiltData>(() => ComputeMoonflow(setup, mfFloor, mfSupport, moonflowDonors));
                moonflowWork.Start(ct);
            }

            var wlOpt = setup.WaterLevel;
            var wArea = setup.WaterArea;
            Func<Vector3, bool>? groundFilter = floor != null ? (Func<Vector3, bool>)(at =>
                OnGround(floor, at)
                && (LegacyPlacement || !wlOpt.HasValue || !wArea.Contains(new Vector2(at.x, at.z)) || at.y > wlOpt.Value + FloraGroundSupport.MinAboveWater)) : null;
            Func<Vector3, bool>? bushFilter = floor != null ? (Func<Vector3, bool>)(at => OnBushGround(floor, at)) : null;
            Func<Vector3, float?>? bushGroundHeight = support != null ? (Func<Vector3, float?>)(at =>
                support.TryFindGround(at, wlOpt, wArea, out float gy) ? (float?)gy : null) : null;

            Action<FoliageRules.PlantIsland, string, Vector3?>? bushAudit = null;
            var bushAuditReasons = placementLogs != null ? new Dictionary<string, int>() : null;
            if (placementLogs != null)
            {
                int logged = 0;
                bushAudit = (isl, verdict, placed) =>
                {
                    bushAuditReasons![verdict] = bushAuditReasons.TryGetValue(verdict, out int cnt) ? cnt + 1 : 1;
                    if (logged < 64 && (verdict.StartsWith("placed", StringComparison.Ordinal) || verdict == "no-solid-ground" || verdict.StartsWith("kind:", StringComparison.Ordinal)))
                    {
                        logged++;
                        string surf = placed.HasValue ? $"groundY={placed.Value.y:F1}" : "none";
                        placementLogs.Add($"ffx flora place: {setup.Room} island kind={isl.Kind} tris={isl.Triangles} anchor=({isl.Anchor.x:F1},{isl.Anchor.y:F1},{isl.Anchor.z:F1}) hM={isl.HeightWorld * .1f:F2} wM={isl.WidthWorld * .1f:F2} -> {verdict} ({surf})");
                    }
                };
            }

            // 7. Bushes, grass, ground cover, and detail — all pure C# off the main thread!
            ct.ThrowIfCancellationRequested();
            bool moonflowBushes = setup.RegionSet != FloraSet.Moonflow || FloraMoonflow.GeneratedBushes(FloraMoonflow.Look);
            if (setup.FoliageBuilt && output.PlantIslands.Count > 0 && (naturalRoom || LegacyPlacement) && moonflowBushes)
                output.Bushes = FloraBushes.ComputeData(output.PlantIslands, setup.High, 2400, bushFilter, bushGroundHeight, bushAudit, LegacyPlacement, output.Biome);

            if (placementLogs != null)
            {
                var summary = new System.Text.StringBuilder();
                foreach (var kv in bushAuditReasons!)
                    summary.Append(summary.Length > 0 ? ", " : "").Append(kv.Key).Append('=').Append(kv.Value);
                placementLogs.Add($"ffx flora place summary: {setup.Room}: natural={naturalRoom} biome={output.Biome} solidTris={support?.TriangleCount ?? 0} islands={output.PlantIslands.Count} [{summary}]");
            }

            ct.ThrowIfCancellationRequested();
            if (setup.FoliageBuilt && groundSources.Count > 0)
            {
                output.Grass = FoliageGrass.ComputeData(groundSources, setup.Density, setup.High ? 60000 : 25000, groundFilter, edges!.EdgeBoost);
                output.Cover = FloraGroundCover.ComputeData(groundSources, setup.High ? 18f : 7f, setup.High ? 14000 : 5000, groundFilter, edges, output.Biome);
            }

            ct.ThrowIfCancellationRequested();
            var canopies = naturalRoom || LegacyPlacement ? (IReadOnlyList<Vector3>)output.TreeCanopies : Array.Empty<Vector3>();
            if (setup.FoliageBuilt && setup.High && (groundSources.Count > 0 || canopies.Count > 0))
                output.Detail = FloraDetail.ComputeData(groundSources, leafParts!, canopies, groundFilter, setup.WaterLevel, plantMatIndices,
                    // lane B578: the Moonflow's banks keep the forest's few wildflowers (the field's meadow is too bright there)
                    setup.RegionSet == FloraSet.Moonflow ? FloraBiome.Forest : output.Biome);

            ct.ThrowIfCancellationRequested();
            if (setup.VinesBuilt && vineParts != null && vineParts.Count > 0)
            {
                int tallCount = Math.Max(output.TreeCanopies.Count, tallPlantMatCount);
                output.Vines = FloraVines.ComputeData(setup.Room, vineParts, totalPlantTris, tallCount, floor, setup.WaterLevel,
                    !setup.FoliageBuilt || setup.High, groundFilter);
            }

            ct.ThrowIfCancellationRequested();
            if (setup.PathDetailBuilt && jointDensityScale > 0f && pathSources != null && pathSources.Count > 0)
            {
                output.JointPlants = FloraJointPlants.ComputeData(pathSources, floor, setup.WaterLevel,
                    !setup.FoliageBuilt || setup.High, 9000, groundFilter, jointDensityScale, output.Biome);
            }

            // Lane B578: the Moonflow's copies of its own plants, on its still water and solid banks, off the walk
            ct.ThrowIfCancellationRequested();
            if (moonflowWork != null) output.Moonflow = moonflowWork.Join();

            // Lane B404: the region's flora set (Macalania's crystal set) on the natural ground the scene classifier finds
            ct.ThrowIfCancellationRequested();
            if (setup.FoliageBuilt || setup.VinesBuilt)
            {
                Func<Vector3, bool> aboveWater = at => !wlOpt.HasValue || !wArea.Contains(new Vector2(at.x, at.z))
                    || at.y > wlOpt.Value + FloraGroundSupport.MinAboveWater;
                ComputeRegionSet(setup, output, floor, indoorRoom, aboveWater, tileCache, ct);
                AddLakePlans(setup, output);
            }

            // Lane B179: record which raw parts were visible and which hidden parts carry flora-relevant terrain/plants
            // so if a room starts partly/fully hidden (battle return, black fade, staged cutscene) and reveals later,
            // FoliageRuntime rebuilds monotonically once those parts turn on.
            int rawCount = setup.RawParts.Count;
            var rawVis = new bool[rawCount];
            var rawRel = new bool[rawCount];
            int hiddenRel = 0;
            for (int pi = 0; pi < setup.Parts.Count; pi++)
            {
                var p = setup.Parts[pi];
                int ri = p.RawIndex;
                if (ri < 0 || ri >= rawCount) continue;
                rawVis[ri] = p.Visible;
                if (p.IsSky) continue;
                bool relevant = false;
                for (int i = 0; i < p.MatIndices.Length; i++)
                {
                    int mi = p.MatIndices[i];
                    if (mi < 0) continue;
                    var mk = output.MatKinds[mi];
                    if (mk == FoliageKind.Ground || mk == FoliageKind.Leaf || mk == FoliageKind.Grass || output.MatPathKinds[mi] != PathKind.None
                        || output.MatNeedsLakeCopy[mi]
                        || (output.Crystal != null && output.SceneKinds != null && FloraMacalania.GrowsOn(output.SceneKinds[mi])))
                    { relevant = true; break; }
                }
                rawRel[ri] = relevant;
                if (relevant && !p.Visible) hiddenRel++;
            }
            output.RawVisible = rawVis;
            output.RawRelevant = rawRel;
            output.HiddenRelevantCount = hiddenRel;

            return output;
        }

        private bool ConsumeWorkerResult(RoomSetup setup)
        {
            var task = setup.WorkerTask!;
            // Lane B215: the worker has ended, so the snapshots it read and any it did not can go (main thread only)
            setup.DisposeSnapshots();
            if (task.IsCanceled || !task.IsCompletedSuccessfully)
            {
                if (task.IsFaulted)
                    Debug.LogWarning($"ffx foliage: {setup.Room}: worker computation failed ({task.Exception?.GetBaseException().Message})");
                return false;
            }
            var output = task.Result;
            setup.Output = output;
            if (VerifyMeshRead) VerifyWorkerMeshRead(setup);

            int matCount = setup.Materials.Count;
            setup.CreatedPlantMats = new Material?[matCount];
            setup.CreatedMossMats = new Material?[matCount];
            setup.CreatedPathMats = new Material?[matCount];
            setup.CreatedLakeMats = new Material?[matCount];

            // Build the budgeted main-thread Unity-asset creation plan:
            // [0 .. PlantMatEnd): create foliage Material copies
            // [PlantMatEnd .. MossMatEnd): create moss Material copies
            // [MossMatEnd .. PathMatEnd): bake path normal/height RTs & create path Material copies
            // [PathMatEnd .. LakeMatEnd): create Macalania lake Material copies (lane B548)
            // [LakeMatEnd .. SwapEnd): Instantiate plant meshes + upload UV7, build Swap objects
            // [SwapEnd .. SwapEnd + 6): walkField upload + 5 GPU GraphicsBuffer uploads (1 step each)
            // then joint plants, vines, the region set and its heroes (steps 6-8) and the Moonflow copies (step 9, lane B578)
            var plantMatList = new List<int>();
            var mossMatList = new List<int>();
            var pathMatList = new List<int>();
            var lakeMatList = new List<int>();
            for (int mi = 0; mi < matCount; mi++)
            {
                if (output.MatNeedsPlantCopy[mi]) plantMatList.Add(mi);
                if (output.MatNeedsMossCopy[mi]) mossMatList.Add(mi);
                if (output.MatPathKinds[mi] != PathKind.None) pathMatList.Add(mi);
                if (output.MatNeedsLakeCopy[mi]) lakeMatList.Add(mi);
            }
            setup.PlantMatEnd = plantMatList.Count;
            setup.MossMatEnd = setup.PlantMatEnd + mossMatList.Count;
            setup.PathMatEnd = setup.MossMatEnd + pathMatList.Count;
            setup.LakeMatEnd = setup.PathMatEnd + lakeMatList.Count;
            setup.SwapEnd = setup.LakeMatEnd + output.PartPlans.Count;
            setup.AssetStepCount = setup.SwapEnd + 10;

            setup.Splitter.Begin(setup.AssetStepCount, step =>
            {
                long began = Stopwatch.GetTimestamp();
                RunAssetStep(setup, step, plantMatList, mossMatList, pathMatList, lakeMatList);
                setup.AddMs(setup.LastAssetTag, began);
            });
            setup.Phase = SetupPhase.CreateUnityAssets;
            return true;
        }

        private void RunAssetStep(RoomSetup setup, int step, List<int> plantMatList, List<int> mossMatList, List<int> pathMatList,
            List<int> lakeMatList)
        {
            var output = setup.Output!;
            if (step < setup.PlantMatEnd)
            {
                setup.LastAssetTag = "Assets:plantMat";
                int mi = plantMatList[step];
                var m = setup.Materials[mi];
                if (m != null && _shader != null)
                {
                    // Keep _AlphaToMask = 0 (like ClassicMap): game leaf vertices carry COLOR_0.a < 1 (down to 0 in Besaid/Kilika),
                    // which under MSAA alpha-to-coverage would erase opaque leaves or double-apply alpha on blended cards.
                    var look = new Material(_shader) { name = m.name + " (foliage)", hideFlags = HideFlags.DontSave };
                    look.CopyPropertiesFromMaterial(m);
                    look.shaderKeywords = m.shaderKeywords;
                    look.renderQueue = m.renderQueue;
                    // lane B401: a plant casts (and swayed, from both faces) whenever its game material is a solid or cut
                    // surface, whatever the map's rule did with the classic material (blended cut cards cast nothing there)
                    look.SetShaderPassEnabled("ShadowCaster", m.GetShaderPassEnabled("ShadowCaster") || Looks.ShadowSettings.PlantCasts(m));
                    setup.CreatedPlantMats![mi] = look;
                    setup.OwnedMaterials.Add(look);
                }
                return;
            }
            if (step < setup.MossMatEnd)
            {
                setup.LastAssetTag = "Assets:mossMat";
                int mi = mossMatList[step - setup.PlantMatEnd];
                var m = setup.Materials[mi];
                if (m != null && _moss != null)
                {
                    var mossMat = _moss.CreateCopy(m, output.MatMeasures[mi].Triangles);
                    if (mossMat != null) setup.CreatedMossMats![mi] = mossMat;
                }
                return;
            }
            if (step < setup.PathMatEnd)
            {
                setup.LastAssetTag = "Assets:pathMat";
                int mi = pathMatList[step - setup.MossMatEnd];
                var m = setup.Materials[mi];
                if (m != null && _pathDetail != null)
                {
                    var surf = _pathDetail.GetOrCreate(m, output.MatPathKinds[mi], output.MatPathReliefs[mi],
                        output.MatMeasures[mi].Triangles, output.IndoorFactor);
                    if (surf != null) setup.CreatedPathMats![mi] = surf.PathMat;
                }
                return;
            }
            if (step < setup.LakeMatEnd)
            {
                setup.LastAssetTag = "Assets:lakeMat";
                int mi = lakeMatList[step - setup.PathMatEnd];
                var m = setup.Materials[mi];
                if (m != null && _lake != null)
                {
                    var lakeMat = _lake.CreateCopy(m, output.MatMeasures[mi].Triangles, output.MatLakeDeep[mi]);
                    if (lakeMat != null) setup.CreatedLakeMats![mi] = lakeMat;
                }
                return;
            }
            if (step < setup.SwapEnd)
            {
                setup.LastAssetTag = "Assets:swapMesh";
                var plan = output.PartPlans[step - setup.LakeMatEnd];
                var p = plan.Part;
                if (p.Renderer == null || p.Mesh == null) return;
                var shared = p.SharedMaterials;
                Material[]? look = null;
                Material[]? withMoss = null;
                Material[]? pathMats = null;
                Material[]? withLake = null;
                for (int i = 0; i < p.MatIndices.Length && i < shared.Length; i++)
                {
                    int mi = p.MatIndices[i];
                    if (mi < 0) continue;
                    var pm = setup.CreatedPlantMats![mi];
                    if (pm != null)
                    {
                        look ??= (Material[])shared.Clone();
                        look[i] = pm;
                    }
                    var mm = setup.CreatedMossMats![mi];
                    if (mm != null)
                    {
                        withMoss ??= (Material[])shared.Clone();
                        withMoss[i] = mm;
                    }
                    var pathM = setup.CreatedPathMats![mi];
                    if (pathM != null)
                    {
                        pathMats ??= (Material[])shared.Clone();
                        pathMats[i] = pathM;
                    }
                    var lakeM = setup.CreatedLakeMats![mi];
                    if (lakeM != null)
                    {
                        withLake ??= (Material[])shared.Clone();
                        withLake[i] = lakeM;
                    }
                }

                Mesh? foliageMesh = null;
                if (plan.HasPlants && plan.Weights != null)
                {
                    long instantiateBegan = Stopwatch.GetTimestamp();
                    foliageMesh = Instantiate(p.Mesh);
                    setup.AddMs("Assets:swapMesh:instantiate", instantiateBegan);
                    foliageMesh.name = p.Mesh.name + " (foliage)";
                    foliageMesh.hideFlags = HideFlags.DontSave;
                    long uvsBegan = Stopwatch.GetTimestamp();
                    foliageMesh.SetUVs(7, plan.Weights);
                    setup.AddMs("Assets:swapMesh:uvs", uvsBegan);
                    long uploadBegan = Stopwatch.GetTimestamp();
                    foliageMesh.UploadMeshData(false);
                    setup.AddMs("Assets:swapMesh:upload", uploadBegan);
                    setup.OwnedMeshes.Add(foliageMesh);
                }
                var swap = new Swap
                {
                    Renderer = p.Renderer,
                    Classic = shared,
                    Active = (Material[])shared.Clone(),
                    Foliage = look,
                    WithMoss = withMoss,
                    PathMats = pathMats,
                    WithLake = withLake,
                    ClassicMesh = p.Mesh,
                    FoliageMesh = foliageMesh,
                    HasPlants = plan.HasPlants && look != null,
                    HasMoss = plan.HasMoss && withMoss != null,
                    HasPath = plan.HasPath && pathMats != null,
                    HasLake = plan.HasLake && withLake != null,
                    IsSky = p.IsSky,
                };
                if (p.Renderer is SkinnedMeshRenderer skin)
                {
                    swap.Skin = skin;
                    swap.HasBones = HasBoneSkinning(skin, p.Mesh);
                }
                else swap.Filter = p.Renderer.GetComponent<MeshFilter>();
                for (int i = 0; i < plan.PlantSubmeshes.Count; i++) swap.Submeshes.Add(plan.PlantSubmeshes[i]);
                setup.StagedSwaps.Add(swap);
                return;
            }
            // Final 6 upload steps (one per frame budget check so GPU uploads never clump into one frame).
            int uploadStep = step - setup.SwapEnd;
            switch (uploadStep)
            {
                case 0:
                    setup.LastAssetTag = "Assets:walkField";
                    // the moss keeps paths bare by it; the lake keeps its deep cracks to the floor's height by it
                    if (_moss != null && (_moss.MaterialCount > 0 || (_lake?.MaterialCount ?? 0) > 0)) _moss.SetWalkField(setup.Floor);
                    break;
                case 1:
                    setup.LastAssetTag = "Assets:underwater";
                    _distHigh = setup.High;
                    _distFull = !setup.FoliageBuilt || setup.High;
                    if (output.Underwater is { AllItems: { Count: > 0 } })
                    {
                        _underwater ??= new FloraUnderwater();
                        _underwater.MaxDistance = FoliageDistances.Underwater(setup.High, DistanceScale);
                        _underwater.ApplyData(output.Underwater);
                    }
                    else _underwater?.Clear();
                    break;
                case 2:
                    setup.LastAssetTag = "Assets:bushes";
                    if (output.Bushes is { AllAnchors: { Count: > 0 } })
                    {
                        _bushes ??= new FloraBushes();
                        _bushes.MaxDistance = FoliageDistances.Bushes(setup.High, DistanceScale);
                        _bushes.ApplyData(output.Bushes);
                    }
                    else _bushes?.Clear();
                    break;
                case 3:
                    setup.LastAssetTag = "Assets:grass";
                    if (output.Grass is { AllBlades: { Count: > 0 } })
                    {
                        _grass ??= new FoliageGrass();
                        _grass.MaxDistance = FoliageDistances.Grass(setup.High, DistanceScale);
                        _grass.MaxBlades = setup.High ? 60000 : 25000;
                        _grass.ApplyData(output.Grass, setup.Materials);
                    }
                    else _grass?.Clear();
                    break;
                case 4:
                    setup.LastAssetTag = "Assets:cover";
                    if (output.Cover is { AllItems: { Count: > 0 } })
                    {
                        _cover ??= new FloraGroundCover();
                        _cover.MaxDistance = FoliageDistances.GroundCover(setup.High, DistanceScale);
                        _cover.MaxItems = setup.High ? 14000 : 5000;
                        _cover.ApplyData(output.Cover, setup.Materials);
                    }
                    else _cover?.Clear();
                    break;
                case 5:
                    setup.LastAssetTag = "Assets:detail";
                    if (output.Detail is { AllItems: { Count: > 0 } })
                    {
                        _detail ??= new FloraDetail();
                        _detail.MaxDistance = FoliageDistances.Detail(DistanceScale);
                        _detail.ApplyData(output.Detail, setup.Materials);
                    }
                    else _detail?.Clear();
                    break;
                case 6:
                    setup.LastAssetTag = "Assets:vines";
                    if (output.Vines is { Indices: { Count: > 0 } })
                    {
                        _vines ??= new FloraVines();
                        _vines.MaxDistance = FoliageDistances.Vines(!setup.FoliageBuilt || setup.High, DistanceScale);
                        _vines.ApplyData(output.Vines);
                    }
                    else _vines?.Clear();
                    if (_vines != null)
                    {
                        _vines.Tint = output.VineTint; // lane B404: zero (the general green vines) outside a region set
                        // round 4: the restyled strands wear the room's leading crystal texture
                        var vs = output.VineSkin;
                        int vm = vs?.MaterialIndex ?? -1;
                        _vines.SkinSource = vs != null && vm >= 0 && vm < setup.Materials.Count ? setup.Materials[vm] : null;
                        _vines.SkinWindow = vs != null && vs.Windows.Length > 0 ? vs.Windows[0] : new Vector4(0, 0, 1, 1);
                        _vines.SkinGlow = vs != null ? new Vector4(vs.Glow.r, vs.Glow.g, vs.Glow.b, 1f) : Vector4.zero;
                    }
                    break;
                case 7:
                    setup.LastAssetTag = "Assets:jointPlants";
                    if (output.JointPlants is { AllItems: { Count: > 0 } })
                    {
                        _jointPlants ??= new FloraJointPlants();
                        _jointPlants.MaxDistance = FoliageDistances.JointPlants(!setup.FoliageBuilt || setup.High, DistanceScale);
                        _jointPlants.ApplyData(output.JointPlants, setup.Materials);
                    }
                    else _jointPlants?.Clear();
                    break;
                case 8:
                    setup.LastAssetTag = "Assets:crystal";
                    if (output.Crystal is { AllItems: { Count: > 0 } })
                    {
                        _crystal ??= new FloraMacalania();
                        _crystal.MaxDistance = FoliageDistances.RegionSet(setup.High, DistanceScale);
                        _crystal.ApplyData(output.Crystal, setup.Materials);
                    }
                    else _crystal?.Clear();
                    if (output.RegionLog != null) Debug.Log(output.RegionLog);
                    // lane B550: the region's hero pieces, with the room's own materials as their skins
                    if (output.Heroes is { } heroes)
                    {
                        _heroes ??= new FloraHeroes();
                        _heroes.ApplyData(heroes, setup.Materials);
                        Debug.Log(heroes.Log);
                    }
                    else _heroes?.Clear();
                    // lane B549: the forest's plants, crystal light, living wood and air
                    if (output.Forest is { IsEmpty: false } forest)
                    {
                        _forest ??= new FloraForest();
                        _forest.ApplyData(forest, setup.Materials, FloraForest.Strengths);
                    }
                    else _forest?.Clear();
                    break;
                case 9:
                    // lane B578: the Moonflow's copies of its own plants, each in the room's own foliage copy of its material
                    // (its own step and timing tag: its mesh building is never hidden under the crystal set's)
                    setup.LastAssetTag = "Assets:moonflow";
                    if (output.Moonflow is { } moonflow)
                    {
                        _moonflow ??= new FloraMoonflow();
                        _moonflow.ApplyData(moonflow, setup.CreatedPlantMats);
                        Debug.Log(moonflow.Log);
                    }
                    else _moonflow?.Clear();
                    break;
            }
        }

        private void CompleteEmptySetup(RoomSetup setup)
        {
            setup.EndGcWatch();
            setup.DisposeStaged(keepCommitted: false);
            _setup = null;
            Ready = true;
            SetupMs = setup.MainThreadMs;
            MaxSetupFrameMs = setup.MaxFrameMs;
            SetupFrames = setup.Frames;
            ArrivalMs = (Stopwatch.GetTimestamp() - setup.WallStart) * 1000.0 / Stopwatch.Frequency;
        }

        private void RevealRoom(RoomSetup setup, long frameStart, double baseMs)
        {
            var output = setup.Output!;
            long commitBegan = Stopwatch.GetTimestamp();

            // Commit material classifications, moss copies, ground list, islands, canopies, and swaps atomically.
            for (int mi = 0; mi < setup.Materials.Count; mi++)
            {
                var m = setup.Materials[mi];
                if (m == null) continue;
                _materials[m] = (output.MatKinds[mi], setup.CreatedPlantMats![mi], output.MatMeasures[mi], output.MatMinY[mi], output.MatMaxY[mi]);
                var mossMat = setup.CreatedMossMats![mi];
                if (mossMat != null) _mossMaterials[m] = mossMat;
                var lakeMat = setup.CreatedLakeMats![mi];
                if (lakeMat != null) _lakeMaterials[m] = lakeMat;
            }
            for (int i = 0; i < output.GroundRefs.Count; i++)
            {
                var g = output.GroundRefs[i];
                var ep = setup.Parts[g.PartIndex];
                if (ep.Renderer != null && ep.Mesh != null && setup.Materials[g.MatIndex] != null)
                    _ground.Add(new FoliageGrass.Ground { Renderer = ep.Renderer, Mesh = ep.Mesh, Submesh = g.Submesh, Material = setup.Materials[g.MatIndex] });
            }
            _plantIslands.AddRange(output.PlantIslands);
            _treeCanopies.AddRange(output.TreeCanopies);
            _swaps.AddRange(setup.StagedSwaps);
            Plants = output.Plants;
            PlantTriangles = output.PlantTriangles;
            StillWaterIslands = output.StillWaterIslands;
            _naturalRoom = output.NaturalRoom;
            RoomBiome = output.Biome;
            _seenVisible = output.RawVisible;
            _relevantParts = output.RawRelevant;
            _hiddenRelevantCount = output.HiddenRelevantCount;
            _lastVisPollFrame = Time.frameCount;
            RoomCeilingCoverage = output.CeilingCoverage;
            RoomIndoorFactor = output.IndoorFactor;
            RoomDesert = output.DesertRoom;
            RoomSandGroundShare = output.SandGroundShare;
            SandMossRefused = output.SandMossRefused;
            SeaFloraRefused = output.SeaFloraRefused;
            JointPlantsComputeMs = output.JointPlants?.ComputeMs ?? 0;
            _moss?.SetRoomWetness(WaterLevel != null, output.NaturalPlantMats, output.NaturalPlantTris, output.GroundMatCount);
            setup.AddMs("Reveal:commit", commitBegan);
            long logsBegan = Stopwatch.GetTimestamp();
            if (output.PlacementLogs != null)
                for (int i = 0; i < output.PlacementLogs.Count; i++) Debug.Log(output.PlacementLogs[i]);
            setup.AddMs("Reveal:logs", logsBegan);

            var text = new System.Text.StringBuilder();
            foreach (var kv in output.Counts) text.Append(text.Length > 0 ? ", " : "").Append(kv.Key).Append(' ').Append(kv.Value);
            Census = text.ToString();

            Ready = true;
            long applyBegan = Stopwatch.GetTimestamp();
            if (_shown || _pathShown || _vinesShown) Apply(_shown, _pathShown, _vinesShown);
            else { _on = false; _pathActive = false; _vinesActive = false; }
            setup.AddMs("Reveal:apply", applyBegan);

            double totalFrameMs = baseMs + (Stopwatch.GetTimestamp() - frameStart) * 1000.0 / Stopwatch.Frequency;
            RecordFrameTime(setup, totalFrameMs, "Reveal", frameStart, baseMs);
            SetupMs = setup.MainThreadMs;
            MaxSetupFrameMs = setup.MaxFrameMs;
            SetupFrames = setup.Frames;
            ArrivalMs = (Stopwatch.GetTimestamp() - setup.WallStart) * 1000.0 / Stopwatch.Frequency;
            setup.AllocEnd = Allocation.AllocCounter.TotalBytes();
            setup.CollectionsEnd = GcCollections();

            setup.DisposeStaged(keepCommitted: true);
            _setup = null;

            double walkMs = _moss?.WalkFieldUploadMs ?? 0;
            setup.EndGcWatch();
            CountPlantShadows();
            Debug.Log($"ffx foliage: {_room}: plant shadows: {PlantShadowDraws} submesh(es) cast alone, {PlantShadowParts} with their part");
            Debug.Log($"ffx foliage: {_room} ({_applied}, {RoomBiome}): {Plants} plant part(s), {PlantTriangles} triangles [{Census}], {StillWaterIslands} still-water island(s); "
                + $"{_ground.Count} grassy ground part(s), {Blades} blade(s), "
                + $"{(_cover?.Ferns ?? 0)} fern(s) + {(_cover?.TallTufts ?? 0)} tall-tuft(s) + {(_cover?.Clovers ?? 0)} clover(s), "
                + $"{(_bushes?.BushCount ?? 0)} bush(es) + {(_bushes?.FernCount ?? 0)} bush-fern(s) + {(_bushes?.GrassClumpCount ?? 0)} bush-grass(es), "
                + $"moss {(_moss?.MaterialCount ?? 0)} mat(s) ({SandMossRefused} sand refused), "
                + $"lake {(_lake?.MaterialCount ?? 0)} mat(s) ({(_lake?.DeepCount ?? 0)} deep ice, {(_lake?.TriangleCount ?? 0)} tris), "
                + $"desert {RoomDesert} (sand ground {RoomSandGroundShare:F2}), sea flora {(SeaFloraRefused ? "refused (enclosed water)" : "allowed")}, "
                + $"path {PathMaterials} mat(s) ({PavedStoneMaterials} stone, {OvergrownPathMaterials} overgrown, {PathUniqueBaked} baked, scale mean {PathMeanReliefScale:F2} max {PathMaxReliefScale:F2}, indoor {RoomIndoorFactor:F2} [sky={RoomHasSky}, ceil={RoomCeilingCoverage:F2}], bake {PathBakeMs:F1} ms), "
                + $"joints {JointPlantCount} ({JointTuftCount} tufts, {JointMossCount} moss, {JointFernCount} ferns, worker {JointPlantsComputeMs:F2} ms), "
                + $"vines {VineCount} ({HangingVineCount} hang, {CatenaryVineCount} cat, {ClimbingVineCount} climb, {VineTriangles} tris), "
                + $"underwater {(_underwater?.SeaGrassCount ?? 0)} seagrass + {(_underwater?.KelpCount ?? 0)} kelp + {(_underwater?.CoralCount ?? 0)} coral + {(_underwater?.MoteCount ?? 0)} motes, "
                + $"{(_detail?.Flowers ?? 0)} flower(s) + {(_detail?.SeedHeads ?? 0)} seed(s) + {(_detail?.FallenLeaves ?? 0)} fallen leaf(s), "
                + $"crystal set {CrystalCount} ({CrystalCountOf(FloraMacalania.Cover)} cover, {CrystalCountOf(FloraMacalania.Spray)} spray, {CrystalCountOf(FloraMacalania.Flower)} flower, {CrystalCountOf(FloraMacalania.Shard)} shard, {CrystalCountOf(FloraMacalania.Mote)} mote); "
                + $"wind {AreaWind.Preset} ({WindStrength:F2}, flutter {WindFlutter:F2}, speed {WindSpeed:F2}); "
                + $"water {(WaterLevel is { } w ? w.ToString("F1") : "none")}; "
                + $"set up in {SetupMs:F1} ms main-thread (max {MaxSetupFrameMs:F1} ms/frame [{setup.MaxFramePhase}] over {SetupFrames} frame(s), visible in {ArrivalMs:F1} ms wall; walkField {walkMs:F1} ms, texture reads {setup.Reads})");
            Debug.Log($"ffx foliage: {_room}: set-up time: {SetupBreakdown(setup)}");
        }

        /// <summary>
        /// Lane B215: the set-up's main-thread ms by step, each without the parts it timed itself (0.05 ms and up),
        /// with the process's bytes allocated meanwhile (64 KB and up), then "unattributed", what no step timed (the
        /// splitter's polling and any pause the thread took between steps); the snapshots' release; what ran
        /// elsewhere: the worker's wall time, bytes and mesh copies, the process's bytes and collections from the
        /// begin to the reveal, the collector's stops (with <c>--foliage-gc-watch</c>) and the steps after which a
        /// collection was noticed, the longest set-up frames, and the last room's teardown. Stopwatch reads only.
        /// </summary>
        private string SetupBreakdown(RoomSetup setup)
        {
            var text = new System.Text.StringBuilder(480);
            double known = 0;
            for (int i = 0; i < setup.StepOrder.Count; i++)
            {
                string step = setup.StepOrder[i];
                double own = setup.StepMs[step] - PartsMs(setup, step);
                known += own;
                AppendStep(text, step, own);
                if (setup.StepBytes.TryGetValue(step, out long bytes) && bytes >= RoomSetup.MinStepBytes)
                {
                    text.Append(" (").Append(Allocation.AllocCounter.FormatBytes(bytes).Replace(" B", ""));
                    if (setup.StepBytesWithWorker.Contains(step)) text.Append(" with the worker's");
                    text.Append(')');
                }
            }
            AppendStep(text, "unattributed", Math.Max(0.0, setup.MainThreadMs - known));
            if (UntimedSplit && setup.UntimedByPhase.Count > 0)
            {
                // which phases' frames it fell in, the largest first
                var byPhase = new List<KeyValuePair<string, double>>(setup.UntimedByPhase);
                byPhase.Sort((a, b) => b.Value.CompareTo(a.Value));
                text.Append(" (");
                for (int i = 0; i < byPhase.Count; i++)
                {
                    if (i > 0) text.Append(", ");
                    text.Append(byPhase[i].Key).Append(' ').Append(FormattableString.Invariant($"{byPhase[i].Value:F1}"));
                }
                text.Append(')');
            }
            if (setup.Snapshots > 0)
                text.Append("; the snapshots were released in ").Append(FormattableString.Invariant($"{setup.ReleaseMs:F1} ms"));
            text.Append("; worker ").Append(FormattableString.Invariant($"{setup.WorkerMs:F1} ms"))
                .Append(" and ").Append(Allocation.AllocCounter.FormatBytes(setup.WorkerBytes))
                .Append(" on its thread");
            if (setup.Snapshots > 0)
                text.Append(" (").Append(setup.Snapshots).Append(" mesh snapshot(s) copied there in ")
                    .Append(FormattableString.Invariant($"{setup.WorkerMeshReadMs:F1} ms"))
                    .Append(FormattableString.Invariant($"; the first took {setup.FirstMeshReadMs:F1} ms, the longest {setup.LongestMeshReadMs:F1}"))
                    .Append(')');
            text.Append(", walk mesh ").Append(FormattableString.Invariant($"{setup.FloorMs:F1} ms"));
            long allocated = Allocation.AllocCounter.Since(setup.AllocStart);
            if (allocated >= 0)
                text.Append("; the process allocated ").Append(Allocation.AllocCounter.FormatBytes(allocated))
                    .Append(" and collected ").Append(setup.CollectionsEnd - setup.Collections).Append(" time(s) meanwhile");
            if (setup.GcWatchEnd)
            {
                text.Append("; the collector stopped the process ").Append(setup.GcPauses).Append(" time(s) for ")
                    .Append(FormattableString.Invariant($"{setup.GcPauseMs:F1} ms (longest {setup.GcLongestMs:F1} ms)"));
                if (setup.GcOtherStalls > 0)
                    text.Append(" and ").Append(setup.GcOtherStalls).Append(" stall(s) had another cause");
            }
            if (setup.GcSteps > 0)
                text.Append("; a collection was noticed after ").Append(setup.GcSteps).Append(" step(s): ")
                    .Append(string.Join("; ", setup.GcStepTags));
            if (setup.SlowFrames.Count > 0)
            {
                text.Append("; longest frames:");
                SortSlowFrames(setup);
                for (int i = 0; i < setup.SlowFrames.Count; i++)
                    text.Append(' ').Append(FormattableString.Invariant($"{setup.SlowFrames[i]:F1}")).Append(" [").Append(setup.SlowFrameTags[i]).Append(']');
            }
            if (_lastTeardownMs > 0)
                text.Append("; the last room's teardown ").Append(FormattableString.Invariant($"{_lastTeardownMs:F1} ms"));
            return text.ToString();
        }

        private static void AppendStep(System.Text.StringBuilder text, string name, double ms)
        {
            if (ms < 0.05) return;
            if (text.Length > 0) text.Append(", ");
            text.Append(name).Append(' ').Append(FormattableString.Invariant($"{ms:F1}"));
        }

        /// <summary>The ms timed as "<c>step:part</c>" under <paramref name="step"/> (any depth).</summary>
        private static double PartsMs(RoomSetup setup, string step)
        {
            double sum = 0;
            string prefix = step + ":";
            foreach (var kv in setup.StepMs)
                if (kv.Key.Length > prefix.Length && kv.Key.StartsWith(prefix, StringComparison.Ordinal)) sum += kv.Value;
            return sum;
        }

        /// <summary>
        /// Lane B215, dev builds (<c>--foliage-verify-mesh-read</c>): copies every mesh the worker copied again on
        /// the main thread and logs whether the two differ, the meshes that differ and where (at most
        /// <see cref="MaxDifferingMeshes"/>), and the layouts the room's meshes use. Its own cost lands in the
        /// Worker:consume step, so a run with it is no measurement of the set-up.
        /// </summary>
        private const int MaxDifferingMeshes = 8;

        private static void VerifyWorkerMeshRead(RoomSetup setup)
        {
            int meshes = 0, differing = 0, values = 0;
            string? first = null;
            var layouts = new HashSet<string>(StringComparer.Ordinal);
            var differ = new List<string>();
            foreach (var kv in setup.MeshCache)
            {
                if (!kv.Value.ByWorker) continue;
                layouts.Add(kv.Value.Describe());
                var reference = new ExtractedMesh();
                FoliageMeshCopy.ReadOnMainThread(kv.Key, reference);
                int diff = kv.Value.CountDifferences(reference);
                meshes++;
                if (diff <= 0) continue;
                differing++;
                values += diff;
                first ??= kv.Key.name;
                if (differ.Count < MaxDifferingMeshes)
                    differ.Add($"{kv.Key.name} ({kv.Value.Describe()}): {kv.Value.DifferenceNote(reference)}");
            }
            Debug.Log($"ffx foliage: {setup.Room}: mesh read check: {meshes} mesh(es) copied by the worker, {differing} differ"
                + (differing > 0 ? $" ({values} value(s), first {first})" : "") + $"; {layouts.Count} layout(s)");
            foreach (var line in differ) Debug.Log($"ffx foliage: {setup.Room}: mesh differs: {line}");
            foreach (var layout in layouts) Debug.Log($"ffx foliage: {setup.Room}: mesh layout: {layout}");
        }

        /// <summary>Sorts the kept slow frames longest first (at most <see cref="RoomSetup.MaxSlowFrames"/>).</summary>
        private static void SortSlowFrames(RoomSetup setup)
        {
            for (int i = 0; i < setup.SlowFrames.Count - 1; i++)
            {
                int best = i;
                for (int j = i + 1; j < setup.SlowFrames.Count; j++) if (setup.SlowFrames[j] > setup.SlowFrames[best]) best = j;
                if (best == i) continue;
                (setup.SlowFrames[i], setup.SlowFrames[best]) = (setup.SlowFrames[best], setup.SlowFrames[i]);
                (setup.SlowFrameTags[i], setup.SlowFrameTags[best]) = (setup.SlowFrameTags[best], setup.SlowFrameTags[i]);
            }
        }


        /// <summary>
        /// Where the room's upgraded plants stand (world space): every <paramref name="every"/>th vertex of each foliage
        /// submesh. The self-check aims its views with them.
        /// </summary>
        internal void PlantPoints(List<Vector3> into, int every = 4)
        {
            if (_parkedForBattle) return;
            var vertices = new List<Vector3>();
            var indices = new List<int>();
            foreach (var s in _swaps)
            {
                if (s.Renderer == null || s.ClassicMesh == null) continue;
                vertices.Clear();
                s.ClassicMesh.GetVertices(vertices);
                var toWorld = s.Renderer.localToWorldMatrix;
                foreach (int sub in s.Submeshes)
                {
                    indices.Clear();
                    s.ClassicMesh.GetIndices(indices, sub);
                    for (int i = 0; i < indices.Count; i += every * 3) into.Add(toWorld.MultiplyPoint3x4(vertices[indices[i]]));
                }
            }
        }

        /// <summary>Lane B75: exposes both classic and foliage/moss/path materials for progressive look-switch shader warm-up.</summary>
        internal void CollectWarmMaterials(HashSet<Material> into)
        {
            if (_parkedForBattle) return;
            foreach (var kv in _materials)
            {
                if (kv.Key != null) into.Add(kv.Key);
                if (kv.Value.Look != null) into.Add(kv.Value.Look);
            }
            foreach (var kv in _mossMaterials)
            {
                if (kv.Key != null) into.Add(kv.Key);
                if (kv.Value != null) into.Add(kv.Value);
            }
            foreach (var kv in _lakeMaterials)
            {
                if (kv.Key != null) into.Add(kv.Key);
                if (kv.Value != null) into.Add(kv.Value);
            }
            if (_pathDetail != null)
            {
                foreach (var s in _pathDetail.Surfaces.Values)
                {
                    if (s.Classic != null) into.Add(s.Classic);
                    if (s.PathMat != null) into.Add(s.PathMat);
                }
            }
        }

        /// <summary>Where the generated grass, vines, and paving joint plants stand (world space, sampled for self-checks).</summary>
        internal IReadOnlyList<Vector3> GrassPoints => ActiveReady ? ((IReadOnlyList<Vector3>?)_grass?.Samples ?? Array.Empty<Vector3>()) : Array.Empty<Vector3>();
        internal IReadOnlyList<Vector3> VinePoints => ActiveReady ? ((IReadOnlyList<Vector3>?)_vines?.Samples ?? Array.Empty<Vector3>()) : Array.Empty<Vector3>();
        internal IReadOnlyList<Vector3> JointPlantPoints => ActiveReady ? ((IReadOnlyList<Vector3>?)_jointPlants?.Samples ?? Array.Empty<Vector3>()) : Array.Empty<Vector3>();

        private static readonly int ApplySlot = LiveLookProfile.Register("FFXU.LiveLook.Foliage");

        /// <summary>Shows the foliage look (true) or the game's own materials and meshes (false), in the room as set.</summary>
        public void Apply(bool on) => Apply(on, on && _pathShown, on && _vinesShown);

        /// <summary>Switches foliage and path-detail material overrides independently with zero allocations (lane B67/R12).</summary>
        public void Apply(bool on, bool pathDetailOn) => Apply(on, pathDetailOn, _vinesActive);

        /// <summary>Switches foliage, path detail, and vines independently with zero allocations (lane B67/R12).</summary>
        public void Apply(bool on, bool pathDetailOn, bool vinesOn)
        {
            if (_parkedForBattle) return;
            using (LiveLookProfile.Enter(ApplySlot))
            {
                _on = on;
                bool pathOn = pathDetailOn && _appliedPathBuilt;
                _pathActive = pathOn;
                _vinesActive = vinesOn && _appliedVinesBuilt;
                foreach (var s in _swaps)
                {
                    if (s.Renderer == null) continue;
                    if (!on && !pathOn)
                    {
                        s.Renderer.sharedMaterials = s.Classic;
                    }
                    else
                    {
                        var dst = s.Active;
                        var classic = s.Classic;
                        var plants = on && s.HasPlants ? s.Foliage : null;
                        var paths = pathOn && s.HasPath ? s.PathMats : null;
                        var moss = on && MossOn && s.HasMoss ? s.WithMoss : null;
                        // lane B548: the frozen lake wins over the paving relief on its ice and snow (plants first)
                        var lake = on && LakeOn && s.HasLake ? s.WithLake : null;
                        for (int i = 0; i < classic.Length; i++)
                        {
                            var cm = classic[i];
                            if (plants != null && plants[i] != cm) dst[i] = plants[i];
                            else if (lake != null && lake[i] != cm) dst[i] = lake[i];
                            else if (paths != null && paths[i] != cm) dst[i] = paths[i];
                            else if (moss != null && moss[i] != cm) dst[i] = moss[i];
                            else dst[i] = cm;
                        }
                        s.Renderer.sharedMaterials = dst;
                    }
                    if (s.HasPlants)
                    {
                        var mesh = on ? s.FoliageMesh : s.ClassicMesh;
                        if (mesh != null)
                        {
                            if (s.Filter != null) s.Filter.sharedMesh = mesh;
                            else if (s.Skin != null) ClassicLibrary.SwapSkinnedMesh(s.Skin, mesh);
                        }
                    }
                }
                if (_swaps.Count > 0) MaterialRevision++;
            }
        }

        private void Restore()
        {
            _pathShown = false;
            _vinesShown = false;
            bool wasParked = _parkedForBattle;
            _parkedForBattle = false;
            Apply(false, false, false);
            _parkedForBattle = wasParked;
            foreach (var s in _swaps) if (s.FoliageMesh != null) Destroy(s.FoliageMesh);
            _swaps.Clear();
        }

        private double _lastTeardownMs;

        /// <summary>Lane B215: the newest <see cref="TeardownRoom"/> on the main thread, ms (its objects are destroyed after the frame).</summary>
        public double LastTeardownMs => _lastTeardownMs;

        /// <summary>Gives the last room's materials and meshes back and drops its layers; the next room's log line reports its time.</summary>
        private void TeardownRoom()
        {
            long began = Stopwatch.GetTimestamp();
            Restore();
            DropRoom();
            _lastTeardownMs = (Stopwatch.GetTimestamp() - began) * 1000.0 / Stopwatch.Frequency;
        }

        private void DropRoom()
        {
            CancelSetup();
            foreach (var m in _materials.Values) if (m.Look != null) Destroy(m.Look);
            _materials.Clear();
            _mossMaterials.Clear();
            _moss?.Clear();
            _lakeMaterials.Clear();
            _lake?.Clear();
            _pathDetail?.Clear();
            _vines?.Clear();
            _jointPlants?.Clear();
            _cover?.Clear();
            _bushes?.Clear();
            _underwater?.Clear();
            _detail?.Clear();
            _crystal?.Clear();
            _heroes?.Clear();
            _moonflow?.Clear();
            _forest?.Clear();
            _ground.Clear();
            _plantIslands.Clear();
            _treeCanopies.Clear();
            _grass?.Clear();
            Floor = null;
            WaterArea = default;
            Plants = PlantTriangles = 0;
            _naturalRoom = false;
            RoomBiome = FloraBiome.Field;
            RoomHasSky = false;
            RoomCeilingCoverage = 0f;
            RoomIndoorFactor = 0f;
            RoomDesert = false; RoomSandGroundShare = 0f; SandMossRefused = 0; SeaFloraRefused = false;
            JointPlantsComputeMs = 0;
            Census = "";
            WaterLevel = null;
            _waterLog.Clear();
            _seenVisible = null;
            _relevantParts = null;
            _hiddenRelevantCount = 0;
            _parkedForBattle = false;
            _parkedRoom = "";
            _parkedPartsRef = null;
            _parkedLookRevision = -1;
            _parkedWaterLevel = null;
            _parkedWaterArea = default;
            _parkedFloor = null;
            _parkedPlants = _parkedPlantTriangles = 0;
            _parkedNaturalRoom = false;
            _parkedRoomBiome = FloraBiome.Field;
            _parkedRoomCeilingCoverage = _parkedRoomIndoorFactor = _parkedRoomSandGroundShare = 0f;
            _parkedRoomHasSky = _parkedRoomDesert = _parkedSeaFloraRefused = false;
            _parkedSandMossRefused = 0;
            _parkedJointPlantsComputeMs = 0;
            _parkedCensus = "";
            _waitHeldBlack = false;
            _waitHeldBlackRoom = "";
            Ready = false;
        }

        /// <summary>Detailed audit of what the rules caught, what drew with FFXU/Foliage/Map, and near-misses (Step 1).</summary>
        internal string AuditSummary()
        {
            var sb = new System.Text.StringBuilder();
            var byKind = new Dictionary<FoliageKind, int>();
            var trisByKind = new Dictionary<FoliageKind, int>();
            foreach (var kv in _materials)
            {
                var k = kv.Value.Kind;
                byKind[k] = byKind.TryGetValue(k, out int n) ? n + 1 : 1;
                trisByKind[k] = trisByKind.TryGetValue(k, out int t) ? t + kv.Value.Measures.Triangles : kv.Value.Measures.Triangles;
            }
            int drawnRenderers = 0, totalSwaps = _swaps.Count;
            var drawnMats = new HashSet<Material>();
            foreach (var s in _swaps)
            {
                if (s.Renderer == null) continue;
                bool active = s.Renderer.enabled && s.Renderer.gameObject.activeInHierarchy;
                if (active) drawnRenderers++;
                foreach (var sm in s.Renderer.sharedMaterials)
                    if (active && sm != null && sm.shader != null && sm.shader.name == "FFXU/Foliage/Map") drawnMats.Add(sm);
            }
            sb.AppendLine($"  audit unique materials ({_materials.Count}): Leaf={byKind.GetValueOrDefault(FoliageKind.Leaf)} ({trisByKind.GetValueOrDefault(FoliageKind.Leaf)}t), "
                + $"Grass={byKind.GetValueOrDefault(FoliageKind.Grass)} ({trisByKind.GetValueOrDefault(FoliageKind.Grass)}t), "
                + $"Frond={byKind.GetValueOrDefault(FoliageKind.Frond)} ({trisByKind.GetValueOrDefault(FoliageKind.Frond)}t), "
                + $"SeaPlant={byKind.GetValueOrDefault(FoliageKind.SeaPlant)} ({trisByKind.GetValueOrDefault(FoliageKind.SeaPlant)}t), "
                + $"Ground={byKind.GetValueOrDefault(FoliageKind.Ground)} ({trisByKind.GetValueOrDefault(FoliageKind.Ground)}t), "
                + $"None={byKind.GetValueOrDefault(FoliageKind.None)}");
            sb.AppendLine($"  audit drawn with FFXU/Foliage/Map: {drawnMats.Count} unique mat(s) across {drawnRenderers}/{totalSwaps} enabled swap renderer(s)");
            sb.AppendLine($"  audit light: dir=({_lastLight.x:F2},{_lastLight.y:F2},{_lastLight.z:F2}) level={_lastLight.w:F2}; water={(WaterLevel is { } wl ? wl.ToString("F1") : "none")} area=({WaterArea.xMin:F0},{WaterArea.yMin:F0})..({WaterArea.xMax:F0},{WaterArea.yMax:F0})");
            foreach (var w in _waterLog) sb.AppendLine("  audit " + w);
            if (_grass != null && _grass.Parts.Count > 0)
                sb.AppendLine($"  audit grass parts: {string.Join("; ", _grass.Parts)} (lifted={_grass.Lifted}, kept={_grass.Blades})");
            foreach (var kv in _materials)
            {
                var (k, _, x, minY, maxY) = kv.Value;
                bool nearMiss = k == FoliageKind.None && x.Triangles > 0 && ((x.Cut && x.CutShare > .08f) || (!x.Cut && x.YellowGreenShare > .25f));
                if (k == FoliageKind.None && !nearMiss) continue;
                bool under = WaterLevel is { } wlvl && minY < wlvl - 1f;
                sb.AppendLine($"  audit mat {(nearMiss ? "MISS" : k.ToString()),-6} tris={x.Triangles,4} cut={(x.Cut ? 1 : 0)} 2s={(x.TwoSided ? 1 : 0)} csh={x.CutShare:F2} rag={x.Ragged:F1} g={x.GreenShare:F2} yg={x.YellowGreenShare:F2} sat={x.Saturation:F2} up={x.UprightShare:F2} ax={x.AxisStructure:F2} sym={x.MirrorSymmetry:F2} h={x.Height:F1} y=[{minY:F0},{maxY:F0}] uw={(under ? 1 : 0)} {kv.Key.name}");
            }
            return sb.ToString();
        }

        /// <summary>Synchronous fallback when AsyncGPUReadback is unavailable (batch / null device).</summary>
        private Color32[]? ReadSmall(Texture texture)
        {
            _probe ??= new RenderTexture(ProbeSize, ProbeSize, 0, GraphicsFormat.R8G8B8A8_UNorm) { name = "Foliage probe", hideFlags = HideFlags.HideAndDontSave };
            _probeRead ??= new Texture2D(ProbeSize, ProbeSize, TextureFormat.RGBA32, false, true) { name = "Foliage probe read", hideFlags = HideFlags.HideAndDontSave };
            _reads++;
            var active = RenderTexture.active;
            Graphics.Blit(texture, _probe);
            RenderTexture.active = _probe;
            _probeRead.ReadPixels(new Rect(0, 0, ProbeSize, ProbeSize), 0, 0, false);
            RenderTexture.active = active;
            return _probeRead.GetPixels32();
        }
    }

    public enum FoliageQuality { Off = 0, Low = 1, High = 2 }
}
