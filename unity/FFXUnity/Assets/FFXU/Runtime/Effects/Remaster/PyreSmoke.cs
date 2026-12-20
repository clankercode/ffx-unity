// FFXU (lane R1b, pyreflies): the pyreflies that rise from a dying fiend, FFXU's own: light and iridescent smoke.
using System;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;
using Camera = UnityEngine.Camera;

namespace FFXU.Runtime.Effects.Remaster
{
    /// <summary>
    /// The death effect's replacement, "Pyreflies: Smoke". At a fiend's death a soft flash, then a dozen points of
    /// light leave its body one after another and spiral up and away, each trailing smoke that stays where it was
    /// left and drifts, a slice through swirling smoke lit by the light that passed through it: thin bright
    /// filaments in iridescent colour (cyan, blue, violet, pink, sea green).
    /// <para>
    /// Where everything is depends on game time alone (<see cref="PyreFlight"/>): the same picture at any frame
    /// rate, frozen while the game is paused. All of it is one mesh, rebuilt each frame on the CPU (smoke ribbons
    /// facing the camera, and a quad for each light and each death's flash), drawn by one shader
    /// (<c>Effects/Resources/FfxuPyreSmoke.shader</c>) in this class's own render pass, just after the game's Main
    /// effects, where the game draws its own pyreflies. Nothing is allocated per frame.
    /// </para>
    /// </summary>
    public sealed partial class PyreSmoke : EffectReplacement
    {
        public const string ShaderName = "FFXU/Remaster/PyreSmoke";
        /// <summary>The fiends that can be dying at once (a battle has at most eight), and the lights of a small fiend's death.</summary>
        public const int Bursts = 8, Flies = 12;
        /// <summary>
        /// The most flies one death may release, and the most all active death bursts share at once: two max-size
        /// deaths. Lane B581 (owner 2026-12-20: an aeon's or a big boss's end releases 100-200): 64 and 192 before.
        /// The fly's cost fell with B202/B210 (a 64-fly death 0.7 ms of GPU on test-box), so 200 at once stay within a
        /// 60 fps frame; a death past the shared budget ends the oldest burst early instead of going over.
        /// </summary>
        public const int MaxFlies = 200, MaxBurstFlies = 2 * MaxFlies;
        /// <summary>Bulk body radii up to this keep the approved dozen; larger bodies add flies per world unit, to MaxFlies.</summary>
        public const float CountRadius = 10f, FliesPerRadius = 4f;
        /// <summary>Body points a burst picks its lights' starts from.</summary>
        public const int Points = 256;
        /// <summary>The body's size when the fiend's model cannot be read (world units).</summary>
        public const float FallbackRadius = 9;
        public const int BurstMaxVertices = MaxBurstFlies * (PyreFlight.MaxSamples * 2 + 4) + Bursts * 4;
        public const int BurstMaxIndices = MaxBurstFlies * ((PyreFlight.MaxSamples - 1) * 6 + 6) + Bursts * 6;
        /// <summary>
        /// Maximum individually placed flies active at once (the opening's 64 and the field rooms' 192: Macalania's
        /// woods draw 115 pyrefly cards at once, lane B197) and trail points per fly.
        /// </summary>
        public const int MaxPlaced = 256;
    /// <summary>Lane B249: the kind a placed field fly's light quad carries in a.w: a normal quad (1) whose glow is
    /// low-passed when narrower than a pixel (the shader's FragLight). With <see cref="FarFlyFade"/> off: 1.</summary>
    internal static float PlacedKind => FarFlyFade ? 1.25f : 1f;
    /// <summary>
    /// The dev escape hatch (<c>--no-far-fly-fade</c>): a far field fly drawn as before lane B249 (a quad held at
    /// 13 px with all its light). Read here, not in <see cref="PyreSmokeMath"/>: Burst compiles that class's static
    /// constructor for the jobs and this read is managed; the jobs get both values as fields.
    /// </summary>
    internal static bool FarFlyFade = GameSettings.Arg("no-far-fly-fade") == null;

    /// <summary>Review (B249): the placed flies' mesh is rebuilt on the next frame, also while paused (a probe's same-frame
    /// A/B of <see cref="FarFlyFade"/>).</summary>
    internal void RebuildPlaced() { if (_placedActiveCount > 0) { _placedDirty = true; _meshDirty = true; } }
        public const int PlacedMaxSamples = 40;
        private const int TrailScratch = PyreFlight.MaxSamples > PlacedMaxSamples ? PyreFlight.MaxSamples : PlacedMaxSamples;
        public const int PlacedMaxVertices = MaxPlaced * (PlacedMaxSamples * 2 + 4);
        public const int PlacedMaxIndices = MaxPlaced * ((PlacedMaxSamples - 1) * 6 + 6);
        public const int MaxVertices = BurstMaxVertices + PlacedMaxVertices;
        public const int MaxIndices = BurstMaxIndices + PlacedMaxIndices;
        /// <summary>Seconds a released placed fly's light fades out over before its remaining smoke trail dissolves.</summary>
        public const float PlacedReleaseFadeSeconds = 0.25f;

        /// <summary>Opaque generational handle to a placed fly managed by <see cref="PyreSmoke"/>.</summary>
        public readonly struct PlacedFlyHandle : IEquatable<PlacedFlyHandle>
        {
            private readonly int _packed;
            internal PlacedFlyHandle(int index, int generation) => _packed = (generation << 12) | ((index + 1) & 0xFFF);
            public bool IsValid => _packed != 0;
            internal int Index => (_packed & 0xFFF) - 1;
            internal int Generation => (int)((uint)_packed >> 12);
            public bool Equals(PlacedFlyHandle other) => _packed == other._packed;
            public override bool Equals(object obj) => obj is PlacedFlyHandle other && _packed == other._packed;
            public override int GetHashCode() => _packed;
            public static bool operator ==(PlacedFlyHandle a, PlacedFlyHandle b) => a._packed == b._packed;
            public static bool operator !=(PlacedFlyHandle a, PlacedFlyHandle b) => a._packed != b._packed;
        }

        private struct PlacedSample
        {
            public Vector3 Position;
            public float Age;
            public float Light;
        }

        private struct PlacedSlot
        {
            public bool Active;
            public bool Releasing;
            public int Generation;
            public int Group;
            public Vector3 Position, PrevPosition;
            public float Light, PrevLight;
            public float Age, PrevAge;
            public float Scale, TrailScale, DriftScale;
            public float History, Step;
            public float Hue, Seed, PhaseY, Size, HeroBoost;
            public float ReleaseAge, ReleaseStartLight, LightEndAge;
            public int RingHead, RingCount;
            public long LastStepIdx;
        }

        private sealed class Burst
        {
            public readonly PyreFly[] Flies = new PyreFly[PyreSmoke.MaxFlies];
            public double Time;
            public long Order;
            public float End, Radius;
            public Vector3 Centre;
            public uint Seed;
            public bool Active;
            public int Count = PyreSmoke.Flies;
        }

        private struct Vertex
        {
            public Vector3 Position;
            /// <summary>Smoke: across (-1..1) times the half-width, its age as a share of the trail (0..1), the fly's age when it was made, 0. Light and flash: the corner (-1..1), the age, 1 or 2.</summary>
            public Vector4 A;
            /// <summary>The colour's place on the palette, a seed, the brightness, and a size (smoke: its half-width, world units).</summary>
            public Vector4 B;
            /// <summary>Smoke: the fly's age (seconds) per world unit along the trail here, for the shader's pixel footprint.</summary>
            public Vector2 C;
        }

        private static readonly int GammaId = Shader.PropertyToID("_PyreGamma"), TimeId = Shader.PropertyToID("_PyreTime"),
            NoiseTexId = Shader.PropertyToID("_PyreNoiseTex"), NoiseInvSizeId = Shader.PropertyToID("_PyreNoiseInvSize"),
            PalTexId = Shader.PropertyToID("_PyrePalTex"), PalScaleOffId = Shader.PropertyToID("_PyrePalScaleOff");
        private const int NoiseW = 128, NoiseH = 16, NoiseD = 128, NoiseWrapX = 108, NoiseWrapY = 10;
        // 8192 texels over 68 palette units: the linear filter's error stays under ~0.1/255 before the strands' gain
        private const int PalWidth = 8192;
        private const float PalMin = -2f, PalSpan = 68f;
        private static Shader s_shader;
        private static Texture3D s_noiseTex;
        private static Texture2D s_palTex;
        private readonly Burst[] _bursts = new Burst[Bursts];
        private readonly Vector3[] _points = new Vector3[Points];
        private readonly BodySampler _sampler = new();
        private readonly float[] _ages = new float[TrailScratch];
        private readonly float[] _lights = new float[TrailScratch];
        private readonly Vector3[] _trail = new Vector3[TrailScratch], _side = new Vector3[TrailScratch];
        private readonly float[] _half = new float[TrailScratch];
        private readonly Vertex[] _vertices = new Vertex[MaxVertices];
        private readonly ushort[] _indices = new ushort[MaxIndices];
        private readonly ushort[] _lightIndices = new ushort[(MaxBurstFlies + MaxPlaced) * 6];
        private readonly ushort[] _flashIndices = new ushort[Bursts * 6];
        private readonly SubMeshDescriptor[] _subMeshes = new SubMeshDescriptor[3];
        private PlacedSlot[] _placed;
        private PlacedSample[] _placedSamples;
        private int _placedActiveCount;
        private bool _meshDirty, _placedDirty, _lastGamma, _hasGamma;
        private bool _builtValid, _builtGamma;
        private Camera _builtCam;
        private Vector3 _builtCamPos;
        private Quaternion _builtCamRot;
        private float _builtNear, _builtFar, _builtAspect;
        private int _builtPixelWidth, _builtPixelHeight, _builtScaledWidth, _builtScaledHeight;
        private Matrix4x4 _builtProj;
        private int _vertexCount, _indexCount, _smokeIndexCount, _lightIndexCount, _flashIndexCount;
        private Mesh _mesh;
        private Material _material;
        private readonly Pass _pass;
        private readonly Action<ScriptableRenderContext, Camera> _enqueue;
        private bool _hooked, _looked;
        private Camera _camera;
        private UniversalAdditionalCameraData _cameraData;
        private int _started, _fromBody;
        private long _nextOrder;
        private Vector3 _lastCentre;
        private float _lastRadius;
        private double _clock;
        /// <summary>For the checks: frames this class's pass drew in, and the most lights drawn in one frame.</summary>
        public long PassFrames { get; private set; }
        /// <summary>For the checks: the vertices and indices of the mesh built last, and how many times Build ran.</summary>
        internal int Vertices => _vertexCount;
        internal int Indices => _indexCount;
        internal int SmokeIndices => _smokeIndexCount;
        internal int LightIndices => _lightIndexCount;
        internal int FlashIndices => _flashIndexCount;
        internal long Builds { get; private set; }
        /// <summary>Burst-only ticks that kept the last mesh because the game was paused and nothing changed (lane B207).</summary>
        internal long PausedBuildsSkipped { get; private set; }
        public int MostLights { get; private set; }
        /// <summary>Lane B197: placed flies left out of the last build, wholly outside the view.</summary>
        public int PlacedCulled { get; private set; }
        private int PlacedCulledNow;
        private readonly Plane[] _frustum = new Plane[6];
        /// <summary>The last burst's body radius (world units) and the number of flies it released.</summary>
        public float LastBodyRadius { get; private set; }
        public int LastFlyCount { get; private set; }
        /// <summary>The flies of all active death bursts (the cap's accounting; placed flies are separate).</summary>
        public int ActiveFlies
        {
            get
            {
                int n = 0;
                foreach (var b in _bursts) if (b != null && b.Active) n += b.Count;
                return n;
            }
        }
        /// <summary>The developer's sandbox's camera (<see cref="FxSandbox"/>), drawn for as the game's is; null in a game.</summary>
        internal static Camera SandboxCamera;

        public PyreSmoke(Transform parent)
        {
            _pass = new Pass(this);
            _enqueue = Enqueue;
        }

        /// <summary>Whether the shader is in this build and runs here.</summary>
        public static bool Available
        {
            get
            {
                if (s_shader == null) s_shader = Shader.Find(ShaderName);
                return s_shader != null && s_shader.isSupported;
            }
        }

        // looked for once (never under the Classic look: the registry does not ask then)
        private bool Ready
        {
            get
            {
                if (!_looked)
                {
                    _looked = true;
                    if (!Available) Debug.LogWarning("ffxu effects: no Smoke pyreflies (the shader is not in this build or does not run here); deaths keep the game's own effect");
                }
                return Available;
            }
        }

        public override int Started => _started;
        /// <summary>For the checks: the bursts whose lights left points on the fiend's body (the rest from the event's place).</summary>
        public int FromBody => _fromBody;
        public override int Showing
        {
            get
            {
                int n = 0;
                foreach (var b in _bursts) if (b != null && b.Active) n++;
                return n;
            }
        }
        /// <summary>Active placed flies (separate from death bursts so death telemetry stays untouched).</summary>
        public int PlacedShowing => _placedActiveCount;

        public override string Describe() => !_looked ? "not used yet" : !Available ? "the shader is not in this build or does not run here"
            : _placedActiveCount == 0
                ? $"{Showing} burst(s) of {_started}, {_fromBody} from body points, {ActiveFlies}/{MaxBurstFlies} active flies, last body {LastBodyRadius:F1} -> {LastFlyCount} flies, at {_lastCentre} flight {_lastRadius:F1}, {_vertexCount} vertices, own pass in {PassFrames} frame(s), at most {MostLights} light(s) at once"
                : $"{Showing} burst(s) of {_started}, {_fromBody} from body points, {_placedActiveCount} placed, {ActiveFlies}/{MaxBurstFlies} active flies, last body {LastBodyRadius:F1} -> {LastFlyCount} flies, at {_lastCentre} flight {_lastRadius:F1}, {_vertexCount} vertices, own pass in {PassFrames} frame(s), at most {MostLights} light(s) at once";

        /// <summary>
        /// A fiend's death: the battle's actors from 0x14 on (the party's own deaths are not this effect) dying the way
        /// a fiend does (<see cref="PyreflyDeath"/>).
        /// </summary>
        public static bool IsFiendDeath(in FxEvent e) => e.Kind == FxEvent.Death && e.BattleActor >= 0x14 && PyreflyDeath(e.DeathKind, e.D);

        /// <summary>The game's death pattern of a fiend's pyrefly fade (its AI's property 79, <c>+0x3f5</c>).</summary>
        public const int FiendPattern = 3;
        /// <summary>The effect part the game plays for it (<c>MsDeathEffectStart</c>: pattern 3 is part 0x2a).</summary>
        public const uint FiendPart = 0x2a;
        /// <summary>The death pattern of a boss whose death entry plays its own end (property 79 = 1, no game effect).</summary>
        public const int BossPattern = 1;

        /// <summary>
        /// Lane B160: whether a monster's death, by the game's own death pattern (<paramref name="pattern"/>, the
        /// monster AI's property 79) and the effect part the game started for it (<paramref name="part"/>, 0: none),
        /// is one the pyreflies replace. Only the fiend fade is: pattern 3 (part 0x2a; 169 of the game's monsters), and
        /// a boss's own end (pattern 1, no part: the native fallback, which already left out a boss the game keeps for
        /// the next cutscene). The machina and the other kinds keep the game's own effect: pattern 4 (part 0x2b: the
        /// Workers, Negator), 5 (0x2c: the Defenders, the Mech series), 8 (0x2c: the YAT/YKT), 2 (0x29: Warrior and
        /// Fallen Monks, Guado Guardians, the summoners Isaaru, Mira and Belgemine), 7 (0x39: shattering) and 0 (none).
        /// </summary>
        public static bool PyreflyDeath(int pattern, uint part) => part == 0 ? pattern == BossPattern || pattern == FiendPattern
            : part == FiendPart;
        public override bool Accepts(in FxEvent e) => IsFiendDeath(e) && Ready;

        public override void OnEvent(in FxEvent e, in EffectContext c)
        {
            if (!Ready) return;
            var world = StateView3D.Instance;
            var rig = e.Slot >= 0 ? world?.RigView((ushort)e.Slot) : null;
            var model = e.Slot >= 0 ? world?.ActorModel((ushort)e.Slot) : null;
            uint seed = e.Serial * 2654435761u + 1;
            int count = rig != null ? _sampler.Sample(rig, _points, seed, model)
                : model != null ? _sampler.Sample(model, _points, seed) : 0;
            Vector3 centre; float radius;
            if (count > 0) { centre = _sampler.BulkCentre; radius = Mathf.Max(_sampler.BulkRadius, 1f); _fromBody++; }
            // lane B581: a held death (RemasterRuntime) goes off once the game stopped drawing the body, so the body
            // is sampled while it was still drawn; without that a boss or an aeon released the fallback dozen
            else if (e.Slot >= 0 && TakeKeptBody((ushort)e.Slot, out count, out centre, out radius)) { _fromBody++; _fromKept++; }
            else { radius = FallbackRadius; centre = e.Position + Vector3.up * radius; }
            ForgetKeptBody(e.Slot);
            Play(centre, radius, seed, count, 0, FlightScale(radius, centre, c.Camera));
        }

        // lane B581: the bodies of held fallback deaths, sampled while the game still drew them (one per slot held)
        private struct KeptBody { public int Slot, Count; public uint Update; public Vector3 Centre; public float Radius; public Vector3[] Points; }
        private readonly KeptBody[] _kept = new KeptBody[Bursts];
        private int _fromKept;
        /// <summary>Lane B581: the updates between two samples of a held body (it moves little while held).</summary>
        public const uint KeepEvery = 4;

        /// <summary>
        /// Lane B581: keeps the body in <paramref name="slot"/> as the game draws it now, for a held death that goes off
        /// once the game has stopped drawing it (<see cref="RemasterRuntime"/>'s fallback hold). Sampled at most every
        /// <see cref="KeepEvery"/> updates; a sample with no points (the body out of the shot) keeps the last good one.
        /// Returns the points kept for the slot.
        /// </summary>
        internal int KeepBody(ushort slot, uint update)
        {
            if (!Ready) return 0;
            int at = -1, free = -1;
            for (int i = 0; i < _kept.Length; i++)
            {
                if (_kept[i].Slot == slot + 1) { at = i; break; }
                if (free < 0 && _kept[i].Slot == 0) free = i;
            }
            if (at >= 0 && _kept[at].Count > 0 && update >= _kept[at].Update && update - _kept[at].Update < KeepEvery) return _kept[at].Count;
            if (at < 0) { if (free < 0) return 0; at = free; }
            var world = StateView3D.Instance;
            var rig = world?.RigView(slot);
            var model = world?.ActorModel(slot);
            ref var k = ref _kept[at];
            k.Points ??= new Vector3[Points];
            uint seed = (uint)slot * 2654435761u + 7u;
            int count = rig != null ? _sampler.Sample(rig, k.Points, seed, model)
                : model != null ? _sampler.Sample(model, k.Points, seed) : 0;
            k.Slot = slot + 1;
            if (count > 0) { k.Count = count; k.Update = update; k.Centre = _sampler.BulkCentre; k.Radius = Mathf.Max(_sampler.BulkRadius, 1f); }
            return k.Count;
        }

        private bool TakeKeptBody(ushort slot, out int count, out Vector3 centre, out float radius)
        {
            for (int i = 0; i < _kept.Length; i++)
            {
                ref var k = ref _kept[i];
                if (k.Slot != slot + 1 || k.Count <= 0) continue;
                Array.Copy(k.Points, _points, k.Count);
                count = k.Count; centre = k.Centre; radius = k.Radius;
                return true;
            }
            count = 0; centre = default; radius = 0;
            return false;
        }

        /// <summary>Lane B581: lets the kept body of <paramref name="slot"/> go (its death went off, or was dropped).</summary>
        internal void ForgetKeptBody(int slot)
        {
            for (int i = 0; i < _kept.Length; i++) if (_kept[i].Slot == slot + 1) { _kept[i].Slot = 0; _kept[i].Count = 0; }
        }

        /// <summary>For the checks: deaths whose body came from a kept sample (lane B581).</summary>
        internal int FromKeptBody => _fromKept;

        /// <summary>For EditMode checks: keeps <paramref name="points"/> body points round <paramref name="centre"/> for <paramref name="slot"/>.</summary>
        internal void KeepBodyForTest(ushort slot, int points, Vector3 centre, float radius)
        {
            ForgetKeptBody(slot);
            for (int i = 0; i < _kept.Length; i++)
            {
                ref var k = ref _kept[i];
                if (k.Slot != 0) continue;
                k.Points ??= new Vector3[Points];
                k.Slot = slot + 1; k.Count = Mathf.Clamp(points, 0, Points); k.Centre = centre; k.Radius = radius;
                for (int j = 0; j < k.Count; j++) k.Points[j] = centre + radius * new Vector3(Mathf.Cos(j), (j % 7) / 7f - 0.5f, Mathf.Sin(j));
                return;
            }
        }

        /// <summary>
        /// Lane B173 (drawing-only check): fires a pyrefly burst sampled from the shown model in <paramref name="slot"/>
        /// through <see cref="Animation.IRigView"/>. Returns the number of surface points sampled (0 if unavailable).
        /// Lane B447: <paramref name="flies"/> &gt; 0 sets the burst's lights (a cutscene death's table row,
        /// <see cref="CutsceneDeaths"/>) instead of the count the body's size gives; it stays within <see cref="MaxFlies"/>.
        /// Lane B581: with <paramref name="flies"/> 0 and <paramref name="most"/> &gt; 0 the body's own count, at most that.
        /// With <paramref name="holdBody"/> (lane B447) the body found is kept, and a later call for the same slot whose
        /// body the game no longer draws (a cutscene fade hides it after the first burst) leaves from that kept body.
        /// </summary>
        internal int TriggerFromRig(ushort slot, Camera camera, uint seed = 1u, int flies = 0, bool holdBody = false, int most = 0)
        {
            if (!Ready) return 0;
            var world = StateView3D.Instance;
            var rig = world?.RigView(slot);
            var model = world?.ActorModel(slot);
            int count = rig != null ? _sampler.Sample(rig, _points, seed, model) : 0;
            Vector3 centre;
            float radius;
            if (count > 0)
            {
                centre = _sampler.BulkCentre;
                radius = Mathf.Max(_sampler.BulkRadius, 1f);
                if (holdBody)
                {
                    _heldBody ??= new Vector3[Points];
                    Array.Copy(_points, _heldBody, count);
                    _heldCount = count; _heldSlot = slot; _heldCentre = centre; _heldRadius = radius;
                }
            }
            else if (holdBody && _heldBody != null && _heldCount > 0 && _heldSlot == slot)
            {
                Array.Copy(_heldBody, _points, _heldCount);
                count = _heldCount; centre = _heldCentre; radius = _heldRadius;
            }
            else return 0;
            _fromBody++;
            // lane B581: no count given: the body's own, within the caller's share of the budget
            if (flies <= 0 && most > 0) flies = Mathf.Min(CountForRadius(radius), most);
            Play(centre, radius, seed, count, 0f, FlightScale(radius, centre, camera), flies);
            return count;
        }

        // lane B447: the body a cutscene death's first burst found (TriggerFromRig holdBody), for its later bursts
        private Vector3[]? _heldBody;
        private int _heldCount, _heldSlot = -1;
        private Vector3 _heldCentre;
        private float _heldRadius;

        /// <summary>Lane B447: forgets the kept body (a new cutscene death starts).</summary>
        internal void ForgetHeldBody() { _heldCount = 0; _heldSlot = -1; }

        /// <summary>For EditMode checks: the points of the body kept for a cutscene death's later bursts.</summary>
        internal int HeldBodyPoints => _heldCount;

        /// <summary>For EditMode checks: keeps <paramref name="points"/> body points for <paramref name="slot"/>.</summary>
        internal void HoldBodyForTest(ushort slot, int points)
        {
            _heldBody ??= new Vector3[Points];
            _heldCount = Mathf.Clamp(points, 0, Points); _heldSlot = slot;
        }

        /// <summary>
        /// How many pyreflies a fiend's body releases: the approved dozen up to <see cref="CountRadius"/> bulk radius,
        /// then <see cref="FliesPerRadius"/> more for every world unit beyond it, capped at <see cref="MaxFlies"/> so
        /// a crowd of big deaths stays within budget. Lane B581: the same line past the old 64 cap (a bulk radius of
        /// 23), so no fiend releases fewer than before and the big bosses and aeons reach 100-200.
        /// </summary>
        public static int CountForRadius(float radius)
        {
            if (float.IsNaN(radius) || radius <= CountRadius) return Flies;
            if (!IsFinite(radius)) return MaxFlies;
            float extra = (radius - CountRadius) * FliesPerRadius;
            if (!IsFinite(extra) || extra >= MaxFlies - Flies) return MaxFlies;
            return Mathf.Clamp(Flies + Mathf.FloorToInt(extra), Flies, MaxFlies);
        }

        /// <summary>
        /// A burst at <paramref name="centre"/> of a body <paramref name="radius"/> across, already
        /// <paramref name="time"/> seconds old; its lights leave from the first <paramref name="points"/> body points
        /// given (<see cref="BodyPoints"/>), or from round the centre when there are none.
        /// </summary>
        internal void Play(Vector3 centre, float radius, uint seed, int points, float time) => Play(centre, radius, seed, points, time, radius);

        /// <summary>
        /// How far the lights fly (world units): the body's size, but never less than a share of the view's height at
        /// the death, so a small fiend seen from afar still sends its lights up and away, not round a small knot.
        /// </summary>
        public static float FlightScale(float radius, Vector3 centre, Camera camera)
        {
            if (camera == null) return radius;
            float depth = Mathf.Max(1f, Vector3.Dot(centre - camera.transform.position, camera.transform.forward));
            return Mathf.Max(radius, MinFlight * depth * ViewHeight(camera));
        }
        /// <summary>The least flight, as a share of the view's height at the death (the sandbox's look at its default depth).</summary>
        public const float MinFlight = 0.22f;
        /// <summary>The share of the view's height a burst's flight is in the sandbox at its default depth: the lights' size is set for it.</summary>
        public const float DesignFlight = 0.155f;

        /// <summary>
        /// The world units <paramref name="camera"/>'s view is high at distance 1, from its projection (the game sets
        /// the projection by hand, with a squeeze and a shift, so its field of view is not the picture's); 0 without one.
        /// </summary>
        public static float ViewHeight(Camera camera)
        {
            if (camera == null) return 0;
            float m11 = camera.projectionMatrix.m11;
            return m11 > 1e-4f ? 2f / m11 : 0;
        }

        internal void Play(Vector3 centre, float radius, uint seed, int points, float time, float flight, int flies = 0)
        {
            _looked = true;
            var b = Take();
            // a reused slot gives its old flies back before the budget is counted
            if (b.Active) b.Active = false;
            int count = flies > 0 ? Mathf.Min(flies, MaxFlies) : Mathf.Min(CountForRadius(radius), MaxBurstFlies);
            float safeRadius = IsFinite(radius) && radius > 0f ? radius : FallbackRadius;
            float safeFlight = IsFinite(flight) && flight > 0f ? flight : safeRadius;
            MakeRoom(count);
            b.Active = true; b.Time = time; b.Order = ++_nextOrder; b.Centre = centre; b.Radius = safeFlight; b.Seed = seed; b.End = 0; b.Count = count;
            for (int i = 0; i < b.Count; i++)
            {
                Vector3 start;
                if (points > 0) start = _points[(int)((i * (long)points) / b.Count + PyreFlight.Hash(seed, (uint)i, 99) % (uint)Math.Max(1, points / b.Count)) % points];
                else
                {
                    // round the centre: a point in the body's sphere, a little flattened
                    float u = PyreFlight.Rand(seed, (uint)i, 90) * 2 - 1, phi = PyreFlight.Rand(seed, (uint)i, 91) * 2 * Mathf.PI;
                    float s = Mathf.Sqrt(1 - u * u), r = safeRadius * 0.7f * Mathf.Pow(PyreFlight.Rand(seed, (uint)i, 92), 0.33f);
                    start = centre + r * new Vector3(s * Mathf.Cos(phi), u * 0.8f, s * Mathf.Sin(phi));
                }
                b.Flies[i] = PyreFlight.Make(centre, safeFlight, start, seed, i, b.Count);
                b.End = Mathf.Max(b.End, PyreFlight.End(b.Flies[i]));
            }
            _started++; _lastCentre = centre; _lastRadius = safeFlight;
            LastBodyRadius = radius; LastFlyCount = b.Count;
            _builtValid = false;
        }

        private static bool IsOlder(Burst candidate, Burst current) =>
            candidate.Time > current.Time || (candidate.Time == current.Time && candidate.Order < current.Order);

        // A burst takes fly slots from the shared budget; a new death past MaxBurstFlies ends the oldest burst
        // early (the same oldest-first reuse as the eighth slot), rather than growing the mesh or the frame cost.
        private void MakeRoom(int count)
        {
            while (ActiveFlies + count > MaxBurstFlies)
            {
                Burst oldest = null;
                foreach (var b in _bursts)
                    if (b != null && b.Active && (oldest == null || IsOlder(b, oldest))) oldest = b;
                if (oldest == null) break;
                oldest.Active = false;
            }
        }

        /// <summary>For EditMode checks: seeds of currently active death bursts.</summary>
        internal void ActiveSeedsForTest(System.Collections.Generic.List<uint> into)
        {
            into.Clear();
            foreach (var b in _bursts) if (b != null && b.Active) into.Add(b.Seed);
        }

        /// <summary>
        /// For the cost check: <paramref name="count"/> deaths side by side in front of the game's camera at
        /// <paramref name="depth"/>, all <paramref name="time"/> seconds old (several fiends dying at once, seen from
        /// close), from round their centres. They are not counted as deaths. False without a camera or the shader.
        /// </summary>
        internal bool Show(int count, float time, float depth, float radius)
        {
            var camera = StateView3D.ClassicCamera;
            if (!Ready || camera == null) return false;
            Kill();
            int started = _started;
            var eye = camera.transform;
            for (int i = 0; i < count && i < Bursts; i++)
            {
                var centre = eye.position + eye.forward * depth + eye.right * ((i - (count - 1) * 0.5f) * radius * 1.6f) - eye.up * radius;
                Play(centre, radius, (uint)(i * 7919 + 12345), 0, time);
            }
            _started = started;
            return true;
        }

        /// <summary>For the checks' crops: the middle of burst <paramref name="burst"/>'s shining lights now; false when none shines.</summary>
        internal bool Centre(int burst, out Vector3 at)
        {
            at = default;
            if ((uint)burst >= Bursts || _bursts[burst] is not { Active: true } b) return false;
            int n = 0;
            for (int i = 0; i < b.Count; i++)
                if (Head(burst, i, out var head)) { at += head; n++; }
            if (n == 0) { at = b.Centre; return true; }
            at /= n;
            return true;
        }

        /// <summary>For the sandbox's crops: where light <paramref name="fly"/> of burst <paramref name="burst"/> is now; false when it is not shining.</summary>
        internal bool Head(int burst, int fly, out Vector3 at)
        {
            at = default;
            if ((uint)burst >= Bursts || _bursts[burst] is not { Active: true } b || (uint)fly >= b.Count) return false;
            float age = (float)b.Time - b.Flies[fly].Delay;
            if (PyreFlight.Light(b.Flies[fly], age) <= 0) return false;
            at = PyreFlight.Head(b.Flies[fly], b.Centre, b.Radius, age);
            return true;
        }

        /// <summary>The body points <see cref="Play"/> reads (the sandbox fills them).</summary>
        internal Vector3[] BodyPoints => _points;

        // a free burst, else the oldest
        private Burst Take()
        {
            Burst oldest = null;
            for (int i = 0; i < _bursts.Length; i++)
            {
                if (_bursts[i] == null) return _bursts[i] = new Burst();
                if (!_bursts[i].Active) return _bursts[i];
                if (oldest == null || IsOlder(_bursts[i], oldest)) oldest = _bursts[i];
            }
            return oldest;
        }

        // ---- placed-fly pool (for non-death world-space pyreflies such as the opening scene) -----------------------

        /// <summary>
        /// Spawns a single world-space pyrefly rendered with the exact same ribbon and light shader pass as death
        /// bursts, without affecting death-burst counters (<see cref="Started"/>, <see cref="FromBody"/>, <see cref="Showing"/>).
        /// </summary>
        public PlacedFlyHandle SpawnPlaced(
            Vector3 pos,
            float light,
            float scale,
            uint seed,
            float trailScale = 0f,
            float driftScale = 0f,
            float history = 0.85f,
            int group = 0,
            float hueOverride = -1f,
            float heroBoost = 1f)
        {
            if (!Ready) return default;
            if (_placed == null)
            {
                _placed = new PlacedSlot[MaxPlaced];
                _placedSamples = new PlacedSample[MaxPlaced * PlacedMaxSamples];
            }

            int idx = -1;
            int releasePick = -1;
            float releaseOldest = -1f;
            int groupPick = -1;
            float groupOldest = -1f;
            int anyPick = 0;
            float anyOldest = -1f;
            for (int i = 0; i < MaxPlaced; i++)
            {
                if (!_placed[i].Active) { idx = i; break; }
                if (_placed[i].Releasing && _placed[i].ReleaseAge > releaseOldest) { releaseOldest = _placed[i].ReleaseAge; releasePick = i; }
                if (_placed[i].Group == group && _placed[i].Age > groupOldest) { groupOldest = _placed[i].Age; groupPick = i; }
                if (_placed[i].Age > anyOldest) { anyOldest = _placed[i].Age; anyPick = i; }
            }
            if (idx < 0) idx = releasePick >= 0 ? releasePick : groupPick >= 0 ? groupPick : anyPick;

            ref var s = ref _placed[idx];
            if (!s.Active) _placedActiveCount++;
            int gen = (s.Generation + 1) & 0x7FFFF;
            if (gen == 0) gen = 1;

            float clampedLight = Clamp01Finite(light);
            float clampedScale = IsFinite(scale) ? Mathf.Max(0.05f, scale) : 0.05f;
            float clampedHistory = IsFinite(history) ? Mathf.Max(0.1f, history) : 0.85f;
            float step = clampedHistory / (PlacedMaxSamples - 2);

            s.Active = true;
            s.Releasing = false;
            s.Generation = gen;
            s.Group = group;
            s.Position = s.PrevPosition = pos;
            s.Light = s.PrevLight = clampedLight;
            s.Age = s.PrevAge = 0f;
            s.Scale = clampedScale;
            s.TrailScale = IsFinite(trailScale) && trailScale > 0f ? trailScale : Mathf.Clamp(clampedScale * 1.9f, 1.0f, 5.5f);
            s.DriftScale = IsFinite(driftScale) && driftScale > 0f ? driftScale : Mathf.Clamp(clampedScale * 0.30f, 0.15f, 1.4f);
            s.History = clampedHistory;
            s.Step = step;
            s.Hue = IsFinite(hueOverride) && hueOverride >= 0f ? hueOverride - Mathf.Floor(hueOverride) : PyreFlight.Rand(seed, 0, 7);
            s.Seed = PyreFlight.Rand(seed, 0, 9);
            s.PhaseY = PyreFlight.Rand(seed, 0, 11) * (2f * Mathf.PI);
            s.Size = 0.88f + 0.24f * PyreFlight.Rand(seed, 0, 8);
            s.HeroBoost = IsFinite(heroBoost) && heroBoost > 0f ? heroBoost : 1f;
            s.ReleaseAge = 0f;
            s.ReleaseStartLight = 0f;
            s.LightEndAge = -1f;
            s.RingHead = -1;
            s.RingCount = 0;
            s.LastStepIdx = 0;

            PushPlacedSample(ref s, idx * PlacedMaxSamples, pos, 0f, clampedLight);
            _placedDirty = true;
            _meshDirty = true;
            return new PlacedFlyHandle(idx, gen);
        }

        /// <summary>Seeds a newly spawned mid-life placed fly's trail buffer from newest-to-oldest world points.</summary>
        public void SeedPlacedTrail(PlacedFlyHandle handle, Vector3[] newestToOldest, int count, float headLight, float trailAgeSpan = -1f) =>
            SeedPlacedTrail(handle, newestToOldest, 0, count, headLight, trailAgeSpan);

        /// <summary>Zero-copy overload for seeding a mid-life placed fly's trail from a slice of a reusable buffer.</summary>
        public void SeedPlacedTrail(PlacedFlyHandle handle, Vector3[] buffer, int offset, int count, float headLight, float trailAgeSpan = -1f)
        {
            if (buffer == null || count < 2 || offset < 0 || offset + count > buffer.Length) return;
            if (!TryGetPlacedSlot(handle, out int idx)) return;
            ref var s = ref _placed[idx];
            float span = IsFinite(trailAgeSpan) && trailAgeSpan > 0f ? Mathf.Clamp(trailAgeSpan, s.Step, s.History) : s.History;
            long maxStep = (long)Math.Floor(span / s.Step + 1e-4);
            if (maxStep < 1) maxStep = 1;
            float clampedLight = Clamp01Finite(headLight);
            s.Position = s.PrevPosition = buffer[offset];
            s.Light = s.PrevLight = clampedLight;
            s.Age = s.PrevAge = span;
            s.Releasing = false;
            s.ReleaseAge = 0f;
            s.LightEndAge = -1f;
            s.RingHead = -1;
            s.RingCount = 0;
            s.LastStepIdx = -1;

            int baseIdx = idx * PlacedMaxSamples;
            long firstStep = Math.Max(0L, maxStep - (PlacedMaxSamples - 2));
            for (long k = firstStep; k <= maxStep; k++)
            {
                float sampleAge = k * s.Step;
                float fracFromHead = span > 1e-5f ? Mathf.Clamp01((span - sampleAge) / span) : 0f;
                float fIdx = fracFromHead * (count - 1);
                int i0 = Math.Min(count - 1, (int)fIdx);
                int i1 = Math.Min(count - 1, i0 + 1);
                float frac = fIdx - i0;
                Vector3 sp = Vector3.Lerp(buffer[offset + i0], buffer[offset + i1], frac);
                PushPlacedSample(ref s, baseIdx, sp, sampleAge, clampedLight);
                s.LastStepIdx = k;
            }
            _placedDirty = true;
            _meshDirty = true;
        }

        /// <summary>
        /// Advances a placed fly to <paramref name="pos"/> and <paramref name="light"/> over <paramref name="dt"/>
        /// game seconds. When <paramref name="dt"/> is 0 (paused), trail age and ring history remain frozen.
        /// </summary>
        public void UpdatePlaced(
            PlacedFlyHandle handle,
            Vector3 pos,
            float light,
            float scale,
            float dt,
            bool resetTrail = false,
            float trailScale = 0f,
            float hueOverride = -1f,
            float heroBoost = -1f)
        {
            if (!TryGetPlacedSlot(handle, out int idx)) return;
            ref var s = ref _placed[idx];
            float clampedLight = Clamp01Finite(light);
            bool changed = false;
            if (s.Releasing) { s.Releasing = false; s.ReleaseAge = 0f; s.LightEndAge = -1f; changed = true; }
            if (IsFinite(scale) && scale > 0f)
            {
                float nextScale = Mathf.Max(0.05f, scale);
                if (nextScale != s.Scale) { s.Scale = nextScale; changed = true; }
            }
            if (IsFinite(trailScale) && trailScale > 0f && trailScale != s.TrailScale) { s.TrailScale = trailScale; changed = true; }
            if (IsFinite(hueOverride) && hueOverride >= 0f)
            {
                float nextHue = hueOverride - Mathf.Floor(hueOverride);
                if (nextHue != s.Hue) { s.Hue = nextHue; changed = true; }
            }
            if (IsFinite(heroBoost) && heroBoost > 0f && heroBoost != s.HeroBoost) { s.HeroBoost = heroBoost; changed = true; }

            int baseIdx = idx * PlacedMaxSamples;
            if (resetTrail)
            {
                s.Position = s.PrevPosition = pos;
                s.Light = s.PrevLight = clampedLight;
                s.Age = s.PrevAge = 0f;
                s.LightEndAge = -1f;
                s.RingHead = -1;
                s.RingCount = 0;
                s.LastStepIdx = 0;
                PushPlacedSample(ref s, baseIdx, pos, 0f, clampedLight);
                _placedDirty = true;
                _meshDirty = true;
                return;
            }
            if (!IsFinite(dt) || dt <= 0f)
            {
                bool posFinite = IsFinite(pos);
                bool prevFinite = IsFinite(s.Position);
                if (posFinite != prevFinite || (posFinite && pos != s.Position)) changed = true;
                s.Position = pos;
                if (clampedLight != s.Light) { s.Light = clampedLight; changed = true; }
                if (s.RingCount == 1 && s.Age == 0f && s.RingHead >= 0)
                {
                    _placedSamples[baseIdx + s.RingHead].Position = pos;
                    _placedSamples[baseIdx + s.RingHead].Light = clampedLight;
                }
                if (changed) { _placedDirty = true; _meshDirty = true; }
                return;
            }

            Vector3 prevPos = s.Position;
            float prevLight = s.Light;
            float prevAge = s.Age;
            float newAge = prevAge + dt;
            s.PrevPosition = prevPos;
            s.PrevLight = prevLight;
            s.PrevAge = prevAge;
            s.Position = pos;
            s.Light = clampedLight;
            s.Age = newAge;

            long targetStep = (long)Math.Floor(newAge / s.Step + 1e-4);
            long firstStep = Math.Max(s.LastStepIdx + 1, targetStep - (PlacedMaxSamples - 1));
            for (long k = firstStep; k <= targetStep; k++)
            {
                float tAge = k * s.Step;
                float u = dt > 1e-6f ? Mathf.Clamp01((tAge - prevAge) / dt) : 1f;
                Vector3 samplePos = IsFinite(prevPos) ? Vector3.Lerp(prevPos, pos, u) : pos;
                PushPlacedSample(ref s, baseIdx, samplePos, tAge, Mathf.Lerp(prevLight, clampedLight, u));
                s.LastStepIdx = k;
            }
            _placedDirty = true;
            _meshDirty = true;
        }

        /// <summary>Smoothly fades out a placed fly over <see cref="PlacedReleaseFadeSeconds"/> and dissolves its trail.</summary>
        public void ReleasePlaced(PlacedFlyHandle handle)
        {
            if (!TryGetPlacedSlot(handle, out int idx)) return;
            ref var s = ref _placed[idx];
            if (s.Releasing) return;
            s.Releasing = true;
            s.ReleaseAge = 0f;
            s.ReleaseStartLight = s.Light;
            if (s.Light <= 0.005f) { s.Light = 0f; s.LightEndAge = s.Age; }
            else s.LightEndAge = -1f;
            _placedDirty = true;
            _meshDirty = true;
        }

        /// <summary>Immediately clears placed flies in <paramref name="group"/> (or all placed flies if negative), leaving death bursts untouched.</summary>
        public void ClearPlaced(int group = -1)
        {
            if (_placed == null || _placedActiveCount == 0) return;
            for (int i = 0; i < MaxPlaced; i++)
            {
                if (!_placed[i].Active) continue;
                if (group >= 0 && _placed[i].Group != group) continue;
                _placed[i].Active = false;
                _placed[i].Releasing = false;
                _placedActiveCount--;
            }
            if (HasAnyActive()) { _placedDirty = true; _meshDirty = true; }
            else { _vertexCount = _indexCount = _smokeIndexCount = _lightIndexCount = _flashIndexCount = 0; _meshDirty = false; _placedDirty = false; _builtValid = false; }
        }

        /// <summary>Records camera gamma state and ensures the render pass hook is installed on the first frame placed flies appear.</summary>
        public void NotePlacedContext(Camera camera, bool gamma)
        {
            _lastGamma = gamma;
            _hasGamma = true;
            if (camera != null && _placedActiveCount > 0 && Ready)
            {
                Hook();
                if (_placedDirty || CameraChanged(camera, gamma)) _meshDirty = true;
            }
        }

        /// <summary>For EditMode tests (where URP beginCameraRendering does not run): rebuilds the mesh synchronously.</summary>
        internal void FlushForTest(Camera camera, bool gamma)
        {
            if (camera == null || !Ready) return;
            _lastGamma = gamma;
            _hasGamma = true;
            _meshDirty = false;
            _placedDirty = false;
            _vertexCount = _indexCount = _smokeIndexCount = _lightIndexCount = _flashIndexCount = 0;
            if (!HasAnyActive()) { _builtValid = false; return; }
            Hook();
            Build(camera, gamma);
        }

        /// <summary>For EditMode tests: invokes the exact beginCameraRendering Enqueue path against <paramref name="camera"/>.</summary>
        internal void EnqueueForTest(Camera camera) => Enqueue(default, camera);

        /// <summary>For EditMode tests: copies the last built mesh's exact vertex attributes and indices.</summary>
        internal void SnapshotMeshForTest(System.Collections.Generic.List<Vector3> pos, System.Collections.Generic.List<Vector4> a,
            System.Collections.Generic.List<Vector4> b, System.Collections.Generic.List<Vector2> c, System.Collections.Generic.List<ushort> idx)
        {
            pos.Clear(); a.Clear(); b.Clear(); c.Clear(); idx.Clear();
            for (int i = 0; i < _vertexCount; i++)
            {
                var v = _builtByJobs ? _jVertices[i] : _vertices[i];
                pos.Add(v.Position);
                a.Add(v.A);
                b.Add(v.B);
                c.Add(v.C);
            }
            for (int i = 0; i < _indexCount; i++) idx.Add(_builtByJobs ? _jIndices[i] : _indices[i]);
        }

        /// <summary>Whether <paramref name="handle"/> still names a live placed fly (a <see cref="Kill"/> drops them all).</summary>
        public bool IsPlacedLive(PlacedFlyHandle handle) => TryGetPlacedSlot(handle, out _);

        private bool TryGetPlacedSlot(PlacedFlyHandle handle, out int idx)
        {
            if (!handle.IsValid || _placed == null) { idx = -1; return false; }
            idx = handle.Index;
            if ((uint)idx >= MaxPlaced) return false;
            return _placed[idx].Active && _placed[idx].Generation == handle.Generation;
        }

        private void PushPlacedSample(ref PlacedSlot s, int baseIdx, Vector3 pos, float age, float light)
        {
            s.RingHead = (s.RingHead + 1) % PlacedMaxSamples;
            if (s.RingCount < PlacedMaxSamples) s.RingCount++;
            _placedSamples[baseIdx + s.RingHead] = new PlacedSample { Position = pos, Age = age, Light = light };
        }

        private bool HasAnyActive()
        {
            if (_placedActiveCount > 0) return true;
            foreach (var b in _bursts) if (b != null && b.Active) return true;
            return false;
        }

        private void AdvanceReleasingPlaced(float dt)
        {
            if (dt <= 0f || _placed == null || _placedActiveCount == 0) return;
            for (int i = 0; i < MaxPlaced; i++)
            {
                ref var s = ref _placed[i];
                if (!s.Active || !s.Releasing) continue;
                s.ReleaseAge += dt;
                float prevAge = s.Age;
                float newAge = prevAge + dt;
                s.PrevAge = prevAge;
                s.Age = newAge;
                if (s.LightEndAge < 0f)
                {
                    float prevLight = s.Light;
                    float f = 1f - Mathf.Clamp01(s.ReleaseAge / PlacedReleaseFadeSeconds);
                    float newLight = s.ReleaseStartLight * f * f * (3f - 2f * f);
                    s.PrevLight = prevLight;
                    s.Light = newLight;
                    int baseIdx = i * PlacedMaxSamples;
                    long targetStep = (long)Math.Floor(newAge / s.Step + 1e-4);
                    long firstStep = Math.Max(s.LastStepIdx + 1, targetStep - (PlacedMaxSamples - 1));
                    for (long k = firstStep; k <= targetStep; k++)
                    {
                        float tAge = k * s.Step;
                        float u = dt > 1e-6f ? Mathf.Clamp01((tAge - prevAge) / dt) : 1f;
                        PushPlacedSample(ref s, baseIdx, s.Position, tAge, Mathf.Lerp(prevLight, newLight, u));
                        s.LastStepIdx = k;
                    }
                    if (s.ReleaseAge >= PlacedReleaseFadeSeconds || newLight <= 0.002f)
                    {
                        s.Light = 0f;
                        s.LightEndAge = newAge;
                    }
                }
                else if (newAge >= s.LightEndAge + s.History)
                {
                    s.Active = false;
                    s.Releasing = false;
                    _placedActiveCount--;
                }
            }
        }

        public override void Tick(string id, in EffectContext c)
        {
            long probe = BenchProbe.Begin();
            try { TickInner(in c); }
            finally { BenchProbe.End("smoke.tick", probe); }
        }

        private void TickInner(in EffectContext c)
        {
            _clock += c.Dt;
            _lastGamma = c.Gamma;
            _hasGamma = true;
            bool any = false;
            foreach (var b in _bursts)
            {
                if (b == null || !b.Active) continue;
                b.Time += c.Dt;
                if (b.Time >= b.End) { b.Active = false; _builtValid = false; continue; }
                any = true;
            }
            if (_placedActiveCount == 0)
            {
                _placedDirty = false;
                var camera = c.Camera;
                if (!any || camera == null) { _vertexCount = _indexCount = _smokeIndexCount = _lightIndexCount = _flashIndexCount = 0; _meshDirty = false; _builtValid = false; return; }
                Hook();
                // lane B207 (B79's rule for the burst-only path too): a paused frame keeps the last mesh when nothing it
                // was built from changed. Burst ages stop with the clock; a new or ended burst (Play, Kill, MakeRoom)
                // clears _builtValid; the camera's pose, projection, pixel size and gamma (F7, a resize, a render scale or
                // speed change) are CameraChanged's; the jobs/managed switch is _builtByJobs.
                if (c.Dt <= 0f && !_meshDirty && _builtByJobs == UseJobs && !CameraChanged(camera, c.Gamma))
                {
                    PausedBuildsSkipped++;
                    return;
                }
                _vertexCount = _indexCount = _smokeIndexCount = _lightIndexCount = _flashIndexCount = 0;
                _meshDirty = false;
                Build(camera, c.Gamma);
                return;
            }
            AdvanceReleasingPlaced(c.Dt);
            if (!any && _placedActiveCount == 0)
            {
                _vertexCount = _indexCount = _smokeIndexCount = _lightIndexCount = _flashIndexCount = 0;
                _meshDirty = false;
                _placedDirty = false;
                _builtValid = false;
                return;
            }
            if (c.Camera != null && Ready) Hook();
            if (c.Dt > 0f || _placedDirty || !_builtValid || _builtByJobs != UseJobs || (c.Camera != null && CameraChanged(c.Camera, c.Gamma)))
                _meshDirty = true;
        }

        internal static uint NoiseHash(int x, int y, int z)
        {
            uint h = ((uint)x * 1597334677u) ^ ((uint)y * 3812015801u) ^ ((uint)z * 2798796415u);
            h = (h ^ (h >> 15)) * 0x2c1b3c6du;
            h ^= h >> 12;
            h *= 0x297a2d39u;
            h ^= h >> 15;
            return h;
        }

        internal static Vector3 EvalPalette(float t)
        {
            float s = 0.5f + 0.5f * Mathf.Sin(6.2832f * t);
            float u = 0.5f + 0.5f * Mathf.Sin(6.2832f * (t * 0.63f + 0.2f));
            var a = new Vector3(0.0f, 0.85f, 1.0f);
            var b = new Vector3(0.3f, 0.35f, 1.0f);
            var c = new Vector3(0.95f, 0.3f, 1.0f);
            var d = new Vector3(0.15f, 1.0f, 0.7f);
            Vector3 cool = Vector3.Lerp(Vector3.Lerp(a, b, s), Vector3.Lerp(c, d, s), u);
            float gs = 0.5f + 0.5f * Mathf.Sin(6.2832f * (t * 0.41f + 0.55f));
            float gt = Mathf.Clamp01((gs - 0.82f) / (0.97f - 0.82f));
            float g = gt * gt * (3f - 2f * gt);
            var w0 = new Vector3(1.0f, 0.2f, 0.55f);
            var w1 = new Vector3(1.0f, 0.62f, 0.12f);
            Vector3 warm = Vector3.Lerp(w0, w1, 0.5f + 0.5f * Mathf.Sin(6.2832f * t * 1.3f));
            return Vector3.Lerp(cool, warm, g);
        }

        // Lane B210: the shader's value noise and palette, baked once from the same maths (no per-pixel integer hash
        // or 4-sin palette). Review fix: the noise holds the hash's exact 16-bit halves (R16G16, 1 MB) and the shader
        // reads the 8 corners and blends in float, as before; the palette is half floats (8192x1, 64 KB). Indices wrap:
        // x in [-20, 107], y in [-6, 9], z in [0, 127] are the hash's own; outside that the noise repeats (128 units of x
        // is ~41 s of a fly's age, of z ~300 s of time), so a frame differs from ffxu-dev's only far along those axes.
        private static void EnsureLookupTextures()
        {
            if (s_noiseTex != null && s_palTex != null) return;
            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            if (s_noiseTex == null)
            {
                var tex = new Texture3D(NoiseW, NoiseH, NoiseD, GraphicsFormat.R16G16_UNorm, TextureCreationFlags.None)
                {
                    name = "FFXU pyreflies (noise 3D)",
                    hideFlags = HideFlags.HideAndDontSave,
                    wrapMode = TextureWrapMode.Repeat,
                    filterMode = FilterMode.Point,
                    anisoLevel = 0
                };
                int count = NoiseW * NoiseH * NoiseD;
                var data = new ushort[count * 2];
                int o = 0;
                for (int z = 0; z < NoiseD; z++)
                for (int y = 0; y < NoiseH; y++)
                {
                    int iy = y >= NoiseWrapY ? y - NoiseH : y;
                    for (int x = 0; x < NoiseW; x++)
                    {
                        int ix = x >= NoiseWrapX ? x - NoiseW : x;
                        uint h = NoiseHash(ix, iy, z);
                        data[o++] = (ushort)(h & 65535u);
                        data[o++] = (ushort)(h >> 16);
                    }
                }
                tex.SetPixelData(data, 0);
                tex.Apply(false, true);
                s_noiseTex = tex;
            }
            if (s_palTex == null)
            {
                var pal = new Texture2D(PalWidth, 1, TextureFormat.RGBAHalf, false, linear: true)
                {
                    name = "FFXU pyreflies (palette LUT)",
                    hideFlags = HideFlags.HideAndDontSave,
                    wrapMode = TextureWrapMode.Clamp,
                    filterMode = FilterMode.Bilinear,
                    anisoLevel = 0
                };
                var pixels = new ushort[PalWidth * 4];
                for (int i = 0; i < PalWidth; i++)
                {
                    Vector3 c = EvalPalette(PalMin + (i / (float)(PalWidth - 1)) * PalSpan);
                    pixels[4 * i] = Mathf.FloatToHalf(c.x); pixels[4 * i + 1] = Mathf.FloatToHalf(c.y);
                    pixels[4 * i + 2] = Mathf.FloatToHalf(c.z); pixels[4 * i + 3] = Mathf.FloatToHalf(1f);
                }
                pal.SetPixelData(pixels, 0);
                pal.Apply(false, true);
                s_palTex = pal;
            }
            double ms = (System.Diagnostics.Stopwatch.GetTimestamp() - start) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            Debug.Log($"ffxu pyre-smoke: noise and palette baked in {ms:F1} ms (once a run)");
        }

#if UNITY_EDITOR
        // Review of B210: the textures are HideAndDontSave statics, so a domain reload in the editor (each test run,
        // each script change) dropped the reference and left 1.1 MB behind. A player frees them at quit.
        [UnityEditor.InitializeOnLoadMethod]
        private static void FreeLookupTexturesOnReload() => UnityEditor.AssemblyReloadEvents.beforeAssemblyReload += () =>
        {
            if (s_noiseTex != null) UnityEngine.Object.DestroyImmediate(s_noiseTex);
            if (s_palTex != null) UnityEngine.Object.DestroyImmediate(s_palTex);
            s_noiseTex = null; s_palTex = null;
        };
#endif

        private void Hook()
        {
            if (_hooked) return;
            _hooked = true;
            RenderPipelineManager.beginCameraRendering += _enqueue;
            EnsureLookupTextures();
            _mesh = new Mesh { name = "FFXU pyreflies (smoke)", hideFlags = HideFlags.HideAndDontSave };
            _mesh.MarkDynamic();
            _mesh.SetVertexBufferParams(MaxVertices,
                new VertexAttributeDescriptor(VertexAttribute.Position, VertexAttributeFormat.Float32, 3),
                new VertexAttributeDescriptor(VertexAttribute.TexCoord0, VertexAttributeFormat.Float32, 4),
                new VertexAttributeDescriptor(VertexAttribute.TexCoord1, VertexAttributeFormat.Float32, 4),
                new VertexAttributeDescriptor(VertexAttribute.TexCoord2, VertexAttributeFormat.Float32, 2));
            _mesh.SetIndexBufferParams(MaxIndices, IndexFormat.UInt16);
            _mesh.subMeshCount = 3;
            _mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 1e6f);
            _material = new Material(s_shader) { name = "FFXU pyreflies (smoke)", hideFlags = HideFlags.HideAndDontSave };
            _material.SetTexture(NoiseTexId, s_noiseTex);
            _material.SetVector(NoiseInvSizeId, new Vector4(1f / NoiseW, 1f / NoiseH, 1f / NoiseD, 0f));
            _material.SetTexture(PalTexId, s_palTex);
            float palScale = (PalWidth - 1) / (PalSpan * PalWidth);
            float palOff = (-PalMin * (PalWidth - 1) / PalSpan + 0.5f) / PalWidth;
            _material.SetVector(PalScaleOffId, new Vector4(palScale, palOff, 0f, 0f));
        }

        private const MeshUpdateFlags Quiet = MeshUpdateFlags.DontValidateIndices | MeshUpdateFlags.DontRecalculateBounds
            | MeshUpdateFlags.DontNotifyMeshUsers | MeshUpdateFlags.DontResetBoneBounds;

        // every burst's smoke, lights and flash into the one mesh: by the Burst jobs (PyreSmoke.Jobs.cs, lane B202), or
        // by the managed build below, the reference they follow
        private void Build(Camera camera, bool gamma)
        {
            Builds++;
            RecordBuiltCamera(camera, gamma);
            _builtByJobs = UseJobs;
            if (_builtByJobs)
            {
                BuildJobs(camera);
                if (Verify) VerifyJobs(camera);
            }
            else BuildManaged(camera);
            if (_vertexCount > 0 && _indexCount > 0)
            {
                if (_builtByJobs)
                {
                    _mesh.SetVertexBufferData(_jVertices, 0, 0, _vertexCount, 0, Quiet);
                    _mesh.SetIndexBufferData(_jIndices, 0, 0, _indexCount, Quiet);
                }
                else
                {
                    _mesh.SetVertexBufferData(_vertices, 0, 0, _vertexCount, 0, Quiet);
                    _mesh.SetIndexBufferData(_indices, 0, 0, _indexCount, Quiet);
                }
                // the vertex range by hand: DontRecalculateBounds leaves it 0, and GL draws by it (DistortionView, MapMarkers)
                // SetSubMeshes updates all three submeshes atomically so changing counts never overlap a prior frame's range.
                _subMeshes[0] = new SubMeshDescriptor(0, _smokeIndexCount) { firstVertex = 0, vertexCount = _vertexCount };
                _subMeshes[1] = new SubMeshDescriptor(_smokeIndexCount, _lightIndexCount) { firstVertex = 0, vertexCount = _vertexCount };
                _subMeshes[2] = new SubMeshDescriptor(_smokeIndexCount + _lightIndexCount, _flashIndexCount) { firstVertex = 0, vertexCount = _vertexCount };
                _mesh.SetSubMeshes(_subMeshes, Quiet);
                _material.SetFloat(GammaId, gamma ? 1 : 0);
                _material.SetFloat(TimeId, (float)(_clock % 1000.0));
            }
        }

        // the managed build into _vertices/_indices (the jobs' reference; --pyre-smoke-managed draws with it)
        private void BuildManaged(Camera camera)
        {
            _smokeIndexCount = _lightIndexCount = _flashIndexCount = 0;
            var eye = camera.transform;
            Vector3 eyeAt = eye.position, forward = eye.forward, right = eye.right, up = eye.up;
            // world units a pixel of a 540-line picture is wide, at distance 1
            float pxPerDist = ViewHeight(camera) / 540f;
            _near = camera.nearClipPlane;
            int lights = 0;
            foreach (var b in _bursts)
            {
                if (b == null || !b.Active) continue;
                float time = (float)b.Time;
                // the death's flash: a soft bloom at the body's centre (lane B581: never wider than FlashMaxHalfPx on the
                // screen, and gone at the near plane: a camera inside the body is not washed white)
                if (time < PyreFlight.Flash)
                {
                    float k = time / PyreFlight.Flash;
                    float depth = Vector3.Dot(b.Centre - eyeAt, forward);
                    float half = PyreSmokeMath.NearCap(b.Radius * (1.4f + 0.6f * k), Mathf.Max(0.5f, depth), pxPerDist, PyreSmokeMath.FlashMaxHalfPx, out float dim);
                    Quad(b.Centre, right, up, half, new Vector4(0, 0, time, 2), new Vector4(PyreFlight.Rand(b.Seed, 0, 50), PyreFlight.Rand(b.Seed, 0, 51), dim * PyreSmokeMath.NearFade(depth, _near), 0));
                }
                for (int i = 0; i < b.Count; i++)
                {
                    ref var f = ref b.Flies[i];
                    float age = time - f.Delay;
                    if (age <= 0) continue;
                    Trail(f, b, age, eyeAt, forward, pxPerDist);
                    float light = PyreFlight.Light(f, age);
                    if (light <= 0) continue;
                    var head = PyreFlight.Head(f, b.Centre, b.Radius, age);
                    float headDepth = Vector3.Dot(head - eyeAt, forward);
                    light *= PyreSmokeMath.NearFade(headDepth, _near);
                    float dist = Mathf.Max(0.5f, headDepth);
                    float px = dist * pxPerDist;
                    // the light's quad: its flare fits inside and fades to nothing before its edge. Its size follows the
                    // burst's on the screen (a far, small burst has small lights, so they don't merge into one blob)
                    float share = b.Radius / Mathf.Max(1e-3f, dist * pxPerDist * 540f);
                    // the quad is as big as the light reaches (its glow and halo are gone by about 28 px of 540): every pixel of it
                    // is paid for, and a burst has a dozen
                    float size = 32 * f.Size * Mathf.Clamp(share / DesignFlight, 0.55f, 1.2f);
                    Quad(head, right, up, size * px, new Vector4(0, 0, age, 1), new Vector4(f.Hue, f.Seed, light, size));
                    lights++;
                }
            }
            if (_placed != null && _placedActiveCount > 0)
            {
                float minDepth = Mathf.Max(0.1f, camera.nearClipPlane * 0.5f);
                // lane B197: a placed fly whose trail and light are wholly outside the view is not built (a field room's
                // flies are mostly off the screen, and each trail is up to PlacedMaxSamples points of ribbon)
                GeometryUtility.CalculateFrustumPlanes(camera, _frustum);
                int culled = 0;
                for (int i = 0; i < MaxPlaced; i++)
                {
                    ref readonly var s = ref _placed[i];
                    if (!s.Active) continue;
                    if (!PlacedInView(in s, i, eyeAt, forward, pxPerDist)) { culled++; continue; }
                    float depth = Vector3.Dot(s.Position - eyeAt, forward);
                    float px = depth * pxPerDist;
                    bool headInFront = depth > minDepth && IsFinite(s.Position) && px > 1e-6f;
                    float rawQuadPx = 0f;
                    float farWarm = 0f;
                    if (headInFront)
                    {
                        float worldRadius = 0.5f * s.Scale * s.HeroBoost;
                        float vanillaPx = worldRadius / px;
                        rawQuadPx = vanillaPx * 4.4f * s.Size;
                        farWarm = PyreSmokeMath.FarWarmth(rawQuadPx / PyreSmokeMath.FarWarmthFloorPx, PyreSmoke.FarFlyFade);
                    }
                    BuildPlacedTrail(in s, i, eyeAt, forward, pxPerDist, minDepth, farWarm);
                    if (!(s.Light > 0.002f) || !headInFront) continue;
                    PyreSmokeMath.PlacedGlow(rawQuadPx, s.Size, PyreSmoke.FarFlyFade, out float quadPx, out float extent);
                    Quad(s.Position, right, up, quadPx * px, new Vector4(0, 0, s.Age, PyreSmoke.PlacedKind), new Vector4(s.Hue, s.Seed, s.Light * PyreSmokeMath.NearFade(depth, _near), extent), farWarm);
                    lights++;
                }
                PlacedCulledNow = culled;
            }
            if (_lightIndexCount > 0) Array.Copy(_lightIndices, 0, _indices, _smokeIndexCount, _lightIndexCount);
            if (_flashIndexCount > 0) Array.Copy(_flashIndices, 0, _indices, _smokeIndexCount + _lightIndexCount, _flashIndexCount);
            MostLights = Math.Max(MostLights, lights);
            PlacedCulled = _placed != null && _placedActiveCount > 0 ? PlacedCulledNow : 0;
        }

        private void Quad(Vector3 at, Vector3 right, Vector3 up, float half, Vector4 a, Vector4 b, float farWarm = 0f)
        {
            if (_vertexCount + 4 > MaxVertices || _indexCount + 6 > MaxIndices) return;
            // a large light quad's height stops at 36 px of 540 (PyreSmokeMath.LightQuadYScale); corner y scaled with it
            float ys = PyreSmokeMath.LightQuadYScale(a.w, b.w);
            int v = _vertexCount;
            var cc = new Vector2(0f, farWarm);
            for (int k = 0; k < 4; k++)
            {
                float x = k == 0 || k == 3 ? -1 : 1, y = (k < 2 ? -1 : 1) * ys;
                _vertices[v + k] = new Vertex { Position = at + half * (x * right + y * up), A = new Vector4(x, y, a.z, a.w), B = b, C = cc };
            }
            if (a.w > 1.5f)
            {
                _flashIndices[_flashIndexCount++] = (ushort)v; _flashIndices[_flashIndexCount++] = (ushort)(v + 1); _flashIndices[_flashIndexCount++] = (ushort)(v + 2);
                _flashIndices[_flashIndexCount++] = (ushort)v; _flashIndices[_flashIndexCount++] = (ushort)(v + 2); _flashIndices[_flashIndexCount++] = (ushort)(v + 3);
            }
            else
            {
                _lightIndices[_lightIndexCount++] = (ushort)v; _lightIndices[_lightIndexCount++] = (ushort)(v + 1); _lightIndices[_lightIndexCount++] = (ushort)(v + 2);
                _lightIndices[_lightIndexCount++] = (ushort)v; _lightIndices[_lightIndexCount++] = (ushort)(v + 2); _lightIndices[_lightIndexCount++] = (ushort)(v + 3);
            }
            _indexCount += 6;
            _vertexCount += 4;
        }

        // Per-fly ribbon width stays crisp on giant bosses instead of scaling linearly with body radius (which drove
        // 400+ px-wide ribbons and heavy overdraw); small fiends up to 12 world units are unchanged.
        internal static float SmokeWidthScale(float flight) =>
            flight <= 12f ? flight : 12f + Mathf.Min(2.5f, (flight - 12f) * 0.1f);

        // the smoke the fly left: a ribbon facing the camera through the trail's points, widening with its age
        private void Trail(in PyreFly f, Burst b, float age, Vector3 eyeAt, Vector3 forward, float pxPerDist)
        {
            int n = PyreFlight.TrailAges(age, f.Life, _ages);
            if (n < 2 || _vertexCount + 2 * n > MaxVertices || _indexCount + 6 * (n - 1) > MaxIndices) return;
            for (int i = 0; i < n; i++)
            {
                _trail[i] = PyreFlight.Smoke(f, b.Centre, b.Radius, _ages[i], age);
                _lights[i] = PyreFlight.Light(f, _ages[i]);
            }
            EmitRibbon(n, age, PyreFlight.History, SmokeWidthScale(b.Radius), f.Hue, f.Seed, eyeAt, forward, pxPerDist, 3f, 7f, false);
        }

        private static bool IsFinite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);

        private static float Clamp01Finite(float v) => IsFinite(v) ? Mathf.Clamp01(v) : 0f;

        private static bool IsFinite(Vector3 v) =>
            !float.IsNaN(v.x) && !float.IsInfinity(v.x)
            && !float.IsNaN(v.y) && !float.IsInfinity(v.y)
            && !float.IsNaN(v.z) && !float.IsInfinity(v.z);

        private static bool ProjectionEqual(in Matrix4x4 a, in Matrix4x4 b) =>
            a.m00 == b.m00 && a.m01 == b.m01 && a.m02 == b.m02 && a.m03 == b.m03
            && a.m10 == b.m10 && a.m11 == b.m11 && a.m12 == b.m12 && a.m13 == b.m13
            && a.m20 == b.m20 && a.m21 == b.m21 && a.m22 == b.m22 && a.m23 == b.m23
            && a.m30 == b.m30 && a.m31 == b.m31 && a.m32 == b.m32 && a.m33 == b.m33;

        private bool CameraChanged(Camera camera, bool gamma)
        {
            if (!_builtValid || !ReferenceEquals(camera, _builtCam) || gamma != _builtGamma) return true;
            var eye = camera.transform;
            if (eye.position != _builtCamPos || eye.rotation != _builtCamRot) return true;
            // lane B207: pixel size, scaled pixel size (render scale), aspect, clip planes and full projection matrix
            // (FFX sets custom squeeze/shift on projectionMatrix, and placed-fly frustum culling reads all of it).
            if (camera.pixelWidth != _builtPixelWidth || camera.pixelHeight != _builtPixelHeight
                || camera.scaledPixelWidth != _builtScaledWidth || camera.scaledPixelHeight != _builtScaledHeight
                || camera.aspect != _builtAspect
                || camera.nearClipPlane != _builtNear || camera.farClipPlane != _builtFar)
                return true;
            var proj = camera.projectionMatrix;
            return !ProjectionEqual(in proj, in _builtProj);
        }

        private void RecordBuiltCamera(Camera camera, bool gamma)
        {
            _builtValid = true;
            _builtCam = camera;
            var eye = camera.transform;
            _builtCamPos = eye.position;
            _builtCamRot = eye.rotation;
            _builtProj = camera.projectionMatrix;
            _builtNear = camera.nearClipPlane;
            _builtFar = camera.farClipPlane;
            _builtPixelWidth = camera.pixelWidth;
            _builtPixelHeight = camera.pixelHeight;
            _builtScaledWidth = camera.scaledPixelWidth;
            _builtScaledHeight = camera.scaledPixelHeight;
            _builtAspect = camera.aspect;
            _builtGamma = gamma;
        }

        /// <summary>
        /// Lane B197: whether any of a placed fly's trail (its kept samples, drifted, at the ribbon's widest) or its light
        /// can be in the view. Conservative: the samples' box, grown by the drift, the ribbon's half-width and the light's
        /// quad at the box's far side, against the camera's planes.
        /// </summary>
        private bool PlacedInView(in PlacedSlot s, int slotIdx, Vector3 eyeAt, Vector3 forward, float pxPerDist)
        {
            if (!IsFinite(s.Position)) return false;
            Vector3 min = s.Position, max = s.Position;
            int baseIdx = slotIdx * PlacedMaxSamples;
            for (int r = 0; r < s.RingCount; r++)
            {
                int ri = (s.RingHead - r + PlacedMaxSamples) % PlacedMaxSamples;
                var p = _placedSamples[baseIdx + ri].Position;
                if (!IsFinite(p)) break;
                min = Vector3.Min(min, p);
                max = Vector3.Max(max, p);
            }
            Vector3 centre = 0.5f * (min + max), extents = 0.5f * (max - min);
            float far = Mathf.Max(0.5f, Vector3.Dot(centre - eyeAt, forward) + extents.magnitude);
            // drift: at most 0.22 up and 0.12 across per second of age, times the drift scale; the ribbon at most
            // 0.275 × its width scale; and 48 px of a 540-line picture at the far side (the light's quad and the
            // ribbon's least width are both less)
            float grow = s.DriftScale * s.History * 0.3f + s.TrailScale * 0.3f + 48f * pxPerDist * far + 0.5f;
            extents += new Vector3(grow, grow, grow);
            return GeometryUtility.TestPlanesAABB(_frustum, new Bounds(centre, 2f * extents));
        }

        private static Vector3 ApplyPlacedDrift(Vector3 pos, float madeAge, float curAge, float driftScale, float phaseY)
        {
            float since = Mathf.Max(0f, curAge - madeAge);
            float a = 2.1f * madeAge + phaseY;
            return pos + driftScale * since * new Vector3(0.12f * Mathf.Sin(a), 0.22f, 0.12f * Mathf.Cos(a));
        }

        private void BuildPlacedTrail(in PlacedSlot s, int slotIdx, Vector3 eyeAt, Vector3 forward, float pxPerDist, float minDepth, float farWarm)
        {
            float newestAge = s.LightEndAge >= 0f ? s.LightEndAge : s.Age;
            float oldestAge = Mathf.Max(0f, s.Age - s.History);
            if (newestAge <= oldestAge + 1e-5f || s.RingCount <= 0) return;

            int baseIdx = slotIdx * PlacedMaxSamples;
            float room = s.Step * 1e-3f;
            int n = 0;

            Vector3 newerRawPos = s.Position;
            if (!IsFinite(newerRawPos)) return;
            float newerAge = newestAge;
            float newerLight = s.LightEndAge >= 0f ? 0f : s.Light;

            Vector3 p0 = ApplyPlacedDrift(newerRawPos, newerAge, s.Age, s.DriftScale, s.PhaseY);
            _trail[n] = p0;
            _ages[n] = newerAge;
            _lights[n] = newerLight;
            n++;
            bool anyInFront = Vector3.Dot(p0 - eyeAt, forward) > minDepth;
            float maxLight = newerLight;

            bool closedTail = false;
            int lastValidRingIdx = -1;
            for (int r = 0; r < s.RingCount; r++)
            {
                int ri = (s.RingHead - r + PlacedMaxSamples) % PlacedMaxSamples;
                ref readonly var smp = ref _placedSamples[baseIdx + ri];
                if (!IsFinite(smp.Position)) { closedTail = true; break; }
                if (smp.Age >= newestAge - room) continue;
                if (smp.Age <= oldestAge + room)
                {
                    float denom = newerAge - smp.Age;
                    float t = denom > 1e-6f ? Mathf.Clamp01((oldestAge - smp.Age) / denom) : 0f;
                    Vector3 rawTail = Vector3.Lerp(smp.Position, newerRawPos, t);
                    float tailLight = Mathf.Lerp(smp.Light, newerLight, t);
                    Vector3 pt = ApplyPlacedDrift(rawTail, oldestAge, s.Age, s.DriftScale, s.PhaseY);
                    _trail[n] = pt;
                    _ages[n] = oldestAge;
                    _lights[n] = tailLight;
                    n++;
                    if (Vector3.Dot(pt - eyeAt, forward) > minDepth) anyInFront = true;
                    if (tailLight > maxLight) maxLight = tailLight;
                    closedTail = true;
                    break;
                }
                if (n < PlacedMaxSamples - 1)
                {
                    Vector3 pt = ApplyPlacedDrift(smp.Position, smp.Age, s.Age, s.DriftScale, s.PhaseY);
                    _trail[n] = pt;
                    _ages[n] = smp.Age;
                    _lights[n] = smp.Light;
                    n++;
                    if (Vector3.Dot(pt - eyeAt, forward) > minDepth) anyInFront = true;
                    if (smp.Light > maxLight) maxLight = smp.Light;
                    newerRawPos = smp.Position;
                    newerAge = smp.Age;
                    newerLight = smp.Light;
                    lastValidRingIdx = ri;
                }
                else
                {
                    // Ring reached max samples before oldestAge: close tail at this sample.
                    Vector3 pt = ApplyPlacedDrift(smp.Position, smp.Age, s.Age, s.DriftScale, s.PhaseY);
                    _trail[n] = pt;
                    _ages[n] = smp.Age;
                    _lights[n] = smp.Light;
                    n++;
                    if (Vector3.Dot(pt - eyeAt, forward) > minDepth) anyInFront = true;
                    if (smp.Light > maxLight) maxLight = smp.Light;
                    closedTail = true;
                    break;
                }
            }

            if (!closedTail && n < PlacedMaxSamples && s.RingCount > 0)
            {
                int oldestRi = (s.RingHead - (s.RingCount - 1) + PlacedMaxSamples) % PlacedMaxSamples;
                if (oldestRi != lastValidRingIdx)
                {
                    ref readonly var smp = ref _placedSamples[baseIdx + oldestRi];
                    if (smp.Age < _ages[n - 1] - room && IsFinite(smp.Position))
                    {
                        Vector3 pt = ApplyPlacedDrift(smp.Position, smp.Age, s.Age, s.DriftScale, s.PhaseY);
                        _trail[n] = pt;
                        _ages[n] = smp.Age;
                        _lights[n] = smp.Light;
                        n++;
                        if (Vector3.Dot(pt - eyeAt, forward) > minDepth) anyInFront = true;
                        if (smp.Light > maxLight) maxLight = smp.Light;
                    }
                }
            }

            if (n < 2 || !anyInFront || !(maxLight > 1e-4f)) return;
            if (_vertexCount + 2 * n > MaxVertices || _indexCount + 6 * (n - 1) > MaxIndices) return;
            EmitRibbon(n, s.Age, s.History, s.TrailScale, s.Hue, s.Seed, eyeAt, forward, pxPerDist, 1.6f, 4.2f, true, farWarm);
        }

        // lane B581: the near plane of the camera the managed build is for (EmitRibbon's near fade)
        private float _near;

        private void EmitRibbon(
            int n,
            float age,
            float history,
            float widthScale,
            float hue,
            float seed,
            Vector3 eyeAt,
            Vector3 forward,
            float pxPerDist,
            float minPxHead,
            float minPxTail,
            bool attenuate,
            float farWarm = 0f)
        {
            int first = _vertexCount;
            float invHistory = 1f / history;
            Vector3 lastSide = Vector3.zero;
            // first each point's side and half-width, then both smoothed along the trail: a half-width that jumps
            // from point to point (the turn's cap is a hard limit) or a side that swings saw-tooths the ribbon's edges
            for (int i = 0; i < n; i++)
            {
                var p = _trail[i];
                var along = _trail[i > 0 ? i - 1 : 0] - _trail[i < n - 1 ? i + 1 : n - 1];
                var view = p - eyeAt;
                var side = Vector3.Cross(along, view);
                float sqrLen = side.sqrMagnitude;
                if (sqrLen > 1e-12f) side *= 1f / Mathf.Sqrt(sqrLen);
                else side = lastSide != Vector3.zero ? lastSide : Vector3.Cross(Vector3.up, view).normalized;
                // no flip from one point to the next (a ribbon turned inside out shows as a fan)
                if (lastSide != Vector3.zero && Vector3.Dot(side, lastSide) < 0f) side = -side;
                lastSide = side;
                _side[i] = side;
                float share = Mathf.Clamp01((age - _ages[i]) * invHistory);
                float sr = Mathf.Sqrt(share);
                float half = widthScale * (0.035f + 0.24f * (sr * Mathf.Sqrt(sr)));
                // no wider than the turn is tight (wider, the inner edge folds back on itself and shows as a fan of spikes)
                if (i > 0 && i < n - 1)
                {
                    float viewSqr = view.sqrMagnitude;
                    if (viewSqr > 1e-10f)
                    {
                        float invViewSqr = 1f / viewSqr;
                        // the turn as the camera sees it: the ribbon folds on the screen, not in the world
                        var s0 = p - _trail[i - 1];
                        var s1 = _trail[i + 1] - p;
                        var d0 = s0 - view * (Vector3.Dot(s0, view) * invViewSqr);
                        var d1 = s1 - view * (Vector3.Dot(s1, view) * invViewSqr);
                        float l0 = d0.magnitude, l1 = d1.magnitude;
                        // lane B581: a segment shorter than the float rounding where it is has no direction to turn by
                        float least = PyreSmokeMath.TurnMinSegment(p.magnitude);
                        if (l0 > least && l1 > least)
                        {
                            var u0 = d0 / l0;
                            var u1 = d1 / l1;
                            float turn = Mathf.Atan2(Vector3.Cross(u0, u1).magnitude, Vector3.Dot(u0, u1));
                            if (turn > 1e-3f) half = Mathf.Min(half, 0.3f * (l0 + l1) / turn);
                        }
                    }
                }
                _half[i] = half;
            }
            // the half-width changes by at most a third from one point to the next (a narrow place narrows its
            // neighbours), and sides are averaged with theirs
            for (int i = 1; i < n; i++) _half[i] = Mathf.Min(_half[i], _half[i - 1] * 1.35f);
            for (int i = n - 2; i >= 0; i--) _half[i] = Mathf.Min(_half[i], _half[i + 1] * 1.35f);
            var before = _side[0];
            for (int i = 1; i < n - 1; i++)
            {
                var here = _side[i];
                var mean = before + 2f * here + _side[i + 1];
                float mSqr = mean.sqrMagnitude;
                _side[i] = mSqr > 1e-8f ? mean * (1f / Mathf.Sqrt(mSqr)) : here;
                before = here;
            }
            for (int i = 0; i < n; i++)
            {
                var p = _trail[i];
                var view = p - eyeAt;
                float share = Mathf.Clamp01((age - _ages[i]) * invHistory);
                float depth = Vector3.Dot(view, forward);
                float dist = Mathf.Max(0.5f, depth);
                // never thinner on the screen than a few pixels, more as the smoke spreads (a far fiend's smoke keeps a body)
                // lane B249: a placed fly's trail keeps its few pixels at any distance; its light follows the width it has
                float floorPx = (minPxHead + minPxTail * Mathf.Sqrt(share)) * dist * pxPerDist;
                float half = Mathf.Max(_half[i], floorPx);
                // lane B581: no wider than NearMaxHalfPx on the screen (its light drops with the width cut: a trail passing
                // the camera stays a thin streak, not a haze over the frame), and gone at the near plane
                half = PyreSmokeMath.NearCap(half, dist, pxPerDist, PyreSmokeMath.NearMaxHalfPx, out float nearDim);
                var side = _side[i];
                float light = attenuate && PyreSmoke.FarFlyFade && _half[i] < floorPx ? _lights[i] * _half[i] / floorPx : _lights[i];
                light *= nearDim * PyreSmokeMath.NearFade(depth, _near);
                // across given times the half-width (the shader divides by the interpolated half-width): each piece
                // of ribbon is a trapezoid, and across interpolated alone kinks at its triangles' diagonal, a saw-tooth
                // at every trail point
                var a = new Vector4(-half, share, _ages[i], 0);
                var bb = new Vector4(hue, seed, light, half);
                // the age the trail spans per world unit here, as the camera sees it (from the neighbouring points,
                // across the view: a trail running toward the camera packs much more age into a pixel, and its
                // smoke's detail must give way there or it aliases)
                int i0 = i > 0 ? i - 1 : 0, i1 = i < n - 1 ? i + 1 : n - 1;
                var delta = _trail[i0] - _trail[i1];
                float viewSqr = view.sqrMagnitude;
                float span = viewSqr > 1e-10f
                    ? (delta - view * (Vector3.Dot(delta, view) / viewSqr)).magnitude
                    : delta.magnitude;
                float ageSpan = Mathf.Abs(_ages[i0] - _ages[i1]);
                var cc = new Vector2(ageSpan / Mathf.Max(span, 1e-4f * (1f + ageSpan)), farWarm);
                _vertices[_vertexCount++] = new Vertex { Position = p - side * half, A = a, B = bb, C = cc };
                a.x = half;
                _vertices[_vertexCount++] = new Vertex { Position = p + side * half, A = a, B = bb, C = cc };
            }
            for (int i = 0; i < n - 1; i++)
            {
                int v = first + 2 * i;
                _indices[_smokeIndexCount++] = (ushort)v; _indices[_smokeIndexCount++] = (ushort)(v + 1); _indices[_smokeIndexCount++] = (ushort)(v + 3);
                _indices[_smokeIndexCount++] = (ushort)v; _indices[_smokeIndexCount++] = (ushort)(v + 3); _indices[_smokeIndexCount++] = (ushort)(v + 2);
                _indexCount += 6;
            }
        }

        public override void Kill()
        {
            foreach (var b in _bursts) if (b != null) b.Active = false;
            if (_placed != null && _placedActiveCount > 0)
            {
                for (int i = 0; i < MaxPlaced; i++) { _placed[i].Active = false; _placed[i].Releasing = false; }
                _placedActiveCount = 0;
            }
            _vertexCount = _indexCount = _smokeIndexCount = _lightIndexCount = _flashIndexCount = 0;
            _meshDirty = false;
            _placedDirty = false;
            _builtValid = false;
            // review (B447): a room change, the Classic switch and quit all come through here
            ForgetHeldBody();
            for (int i = 0; i < _kept.Length; i++) { _kept[i].Slot = 0; _kept[i].Count = 0; }
        }

        private void Enqueue(ScriptableRenderContext context, Camera camera)
        {
            if (camera == null || camera != StateView3D.ClassicCamera && camera != SandboxCamera) return;
            bool gamma = _hasGamma ? _lastGamma : !camera.allowHDR;
            if (_meshDirty || (HasAnyActive() && (_builtByJobs != UseJobs || CameraChanged(camera, gamma))))
            {
                _meshDirty = false;
                _placedDirty = false;
                _vertexCount = _indexCount = _smokeIndexCount = _lightIndexCount = _flashIndexCount = 0;
                if (HasAnyActive())
                {
                    Hook();
                    long probe = BenchProbe.Begin();
                    Build(camera, gamma);
                    BenchProbe.End("smoke.build", probe);
                }
                else
                {
                    _builtValid = false;
                }
            }
            if (_indexCount == 0) return;
            if (camera != _camera) { _camera = camera; _cameraData = camera.GetUniversalAdditionalCameraData(); }
            if (_cameraData != null) _cameraData.scriptableRenderer?.EnqueuePass(_pass);
        }

        private void Draw(RasterCommandBuffer cmd)
        {
            if (_indexCount == 0) return;
            PassFrames++;
            if (_smokeIndexCount > 0) cmd.DrawMesh(_mesh, Matrix4x4.identity, _material, 0, 0);
            if (_lightIndexCount > 0) cmd.DrawMesh(_mesh, Matrix4x4.identity, _material, 1, 1);
            if (_flashIndexCount > 0) cmd.DrawMesh(_mesh, Matrix4x4.identity, _material, 2, 2);
        }

        /// <summary>
        /// One event after the game's own Main effects pass, where the game draws its own pyreflies: after a battle
        /// map's haze sheet (the first draw of that pass), so the lights are not dimmed under it, and before the
        /// game's DTT effects. Colour only, reading the scene's depth.
        /// </summary>
        private sealed class Pass : ScriptableRenderPass
        {
            internal const RenderPassEvent Event = (RenderPassEvent)((int)RenderPassEvent.AfterRenderingTransparents + 1);
            private readonly PyreSmoke _owner;
            internal Pass(PyreSmoke owner)
            {
                _owner = owner;
                renderPassEvent = Event;
                requiresIntermediateTexture = true;
            }
            private sealed class Data { public PyreSmoke Owner; }
            public override void RecordRenderGraph(RenderGraph graph, ContextContainer data)
            {
                var resources = data.Get<UniversalResourceData>();
                using var builder = graph.AddRasterRenderPass<Data>("FFXU pyreflies (smoke)", out var pass);
                pass.Owner = _owner;
                builder.SetRenderAttachment(resources.activeColorTexture, 0, AccessFlags.ReadWrite);
                if (resources.activeDepthTexture.IsValid()) builder.SetRenderAttachmentDepth(resources.activeDepthTexture, AccessFlags.Read);
                builder.AllowPassCulling(false);
                builder.SetRenderFunc(static (Data p, RasterGraphContext ctx) => p.Owner.Draw(ctx.cmd));
            }
        }

        public override void Dispose()
        {
            if (_hooked) { _hooked = false; RenderPipelineManager.beginCameraRendering -= _enqueue; }
            Kill();
            // CoreUtils.Destroy: Destroy in a player, DestroyImmediate in the editor (the EditMode tests build the mesh)
            CoreUtils.Destroy(_mesh);
            CoreUtils.Destroy(_material);
            _mesh = null; _material = null;
            DisposeJobBuffers();
        }
    }

    public static partial class RemasterDefaults
    {
        static partial void InstallPyreflies(Transform parent) =>
            EffectReplacements.Register(EffectReplacements.DeathKey, new PyreSmoke(parent), RemasterRuntime.PyrefliesSetting);
    }
}
