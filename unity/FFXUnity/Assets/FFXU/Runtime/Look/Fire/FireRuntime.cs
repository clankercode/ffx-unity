// FFXU (lane B59, intro-fire): runtime coordinator for Pass::Ui2d opening fade/credits overlay,
// Remastered fire look (opening campfire + detected braziers), and opening pyreflies.
#nullable enable
using System;
using System.Collections.Generic;
using FFXU.Runtime.Effects;
using FFXU.Runtime.Effects.Remaster;
using UnityEngine;

namespace FFXU.Runtime.Looks.Fire
{
    [DefaultExecutionOrder(155)]
    internal sealed class FireRuntime : MonoBehaviour
    {
        internal static FireRuntime? Instance { get; private set; }
        internal Ui2dOverlay? Ui2d { get; private set; }
        internal FireReplacement? Fire { get; private set; }
        internal OpeningPyreflies? Pyreflies { get; private set; }
        /// <summary>Lane B197: every other field room's and cutscene's pyrefly cards, a Remastered pyrefly each.</summary>
        internal FieldPyreflies? FieldPyreflies { get; private set; }

        private readonly List<FireSource> _detected = new List<FireSource>(FireDetector.MaxDetected);
        private readonly List<string> _detectedIds = new List<string>(FireDetector.MaxDetected);
        private readonly List<FireObservation> _detectedObs = new List<FireObservation>(FireDetector.MaxDetected);
        /// <summary>
        /// Lane B65: the detected fires' ids registered with <see cref="EffectReplacements"/> (so the game's card is
        /// skipped, not drawn under the new flame), with the last capture revision each was seen in.
        /// </summary>
        private readonly Dictionary<string, int> _hidden = new Dictionary<string, int>(FireDetector.MaxDetected);
        private readonly List<string> _release = new List<string>(FireDetector.MaxDetected);
        private readonly List<string> _keepParked = new List<string>(FireDetector.MaxDetected);
        private readonly HashSet<string> _presentIds = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> _roomSeenIds = new HashSet<string>(StringComparer.Ordinal);
        private readonly List<string> _hideIds = new List<string>(FireDetector.MaxDetected);
        private readonly HashSet<string> _hideSet = new HashSet<string>(StringComparer.Ordinal);
        private readonly Dictionary<ushort, string> _fpIdCache = new Dictionary<ushort, string>(64);
        private byte[] _fpEntryBuf = new byte[2048];
        private readonly List<FpEntry> _fpEntries = new List<FpEntry>(64);
        private bool _hasFpEntries;

        /// <summary>Lane B122: number of Classic-draw captures sampled per fire before locking its size for the visit (~0.6s at 30 Hz so particle emitters reach steady-state height).</summary>
        internal const int MeasuredSettleSamples = 18;
        /// <summary>
        /// Lane B136: screen probes per fire per visit (FireScreenProbe), one per capture at most, then locked. Their
        /// medians feed the strength rule; their spread is the fire's flicker.
        /// </summary>
        internal const int ScreenProbes = 6;
        private const int MeasuredWindowSize = 9;
        private const int MeasuredPoolCapacity = 64;

        /// <summary>
        /// Lane B122/B131: one fire's settling Classic-draw samples (median of the latest window, locked after
        /// <see cref="MeasuredSettleSamples"/>). Also used by <see cref="FireReplacement"/> for the hero campfire.
        /// </summary>
        internal sealed class MeasuredSlot
        {
            public readonly float[] Radius = new float[MeasuredSettleSamples];
            public readonly float[] Height = new float[MeasuredSettleSamples];
            public readonly float[] OffsetY = new float[MeasuredSettleSamples];
            public readonly float[] RawHoriz = new float[MeasuredSettleSamples];
            public readonly float[] RawSpanY = new float[MeasuredSettleSamples];
            public readonly float[] RawMinY = new float[MeasuredSettleSamples];
            public readonly float[] RawSpanX = new float[MeasuredSettleSamples];
            public readonly float[] RawSpanZ = new float[MeasuredSettleSamples];
            public readonly float[] OffsetX = new float[MeasuredSettleSamples];
            public readonly float[] OffsetZ = new float[MeasuredSettleSamples];
            public readonly float[] MeanLum = new float[MeasuredSettleSamples];
            public readonly float[] PeakLum = new float[MeasuredSettleSamples];
            public readonly float[] Opacity = new float[MeasuredSettleSamples];
            public readonly float[] ColorR = new float[MeasuredSettleSamples];
            public readonly float[] ColorG = new float[MeasuredSettleSamples];
            public readonly float[] ColorB = new float[MeasuredSettleSamples];
            public readonly float[] Warmth = new float[MeasuredSettleSamples];
            public readonly float[] SmokeShare = new float[MeasuredSettleSamples];
            public readonly float[] Aspect = new float[MeasuredSettleSamples];
            public readonly float[] FlameQuads = new float[MeasuredSettleSamples];
            public readonly float[] SmokeQuads = new float[MeasuredSettleSamples];
            public int SampleCount;
            public bool AnyLook;
            public FireMeasuredSize Current;

            // Lane B136: the fire's Classic draws probed on screen (FireScreenProbe), a few times while it settles.
            public readonly float[] ScreenMean = new float[ScreenProbes];
            public readonly float[] ScreenPeak = new float[ScreenProbes];
            public readonly float[] ScreenCoverage = new float[ScreenProbes];
            public readonly float[] ScreenOpacity = new float[ScreenProbes];
            public readonly float[] ScreenSmoke = new float[ScreenProbes];
            public readonly float[] ScreenGrey = new float[ScreenProbes];
            public readonly float[] ScreenR = new float[ScreenProbes];
            public readonly float[] ScreenG = new float[ScreenProbes];
            public readonly float[] ScreenB = new float[ScreenProbes];
            public readonly float[] ScreenTotal = new float[ScreenProbes];
            public int ScreenCount;
            /// <summary>Review (B136): consecutive empty read-backs (0 lit and 0 covered pixels); stops endless retries.</summary>
            public int ScreenEmptyCount;
            internal const int MaxEmptyScreenProbes = 3;
            public ushort ProgIndex;
            public string? Id;
            /// <summary>Capture revision of the last probe asked for (one probe per capture at most).</summary>
            public int ProbeRevision = -1;
            /// <summary>Review (B136): backoff after rejected queues (behind camera / no draws); reset when camera moves.</summary>
            public int ProbeMisses;
            public int NextProbeRevision = -1;
            /// <summary>Capture revision of the last draw sample (a capture is sampled once, also when stepped again).</summary>
            public int SampleRevision = -1;
            /// <summary>Probes asked for and not back yet (at most one at a time).</summary>
            public bool ScreenPending;
            /// <summary><see cref="Time.frameCount"/> of the first and the last probe drawn, for the hitch report.</summary>
            public int FirstProbeFrame, LastProbeFrame;
            private FireLookMetrics _screen;

            public bool ScreenLocked => ScreenCount >= ScreenProbes;
            public bool ScreenDone => ScreenLocked || ScreenEmptyCount >= MaxEmptyScreenProbes;

            public void Reset()
            {
                SampleCount = 0;
                AnyLook = false;
                Current = default;
                ScreenCount = 0;
                ScreenEmptyCount = 0;
                ScreenPending = false;
                ProbeRevision = -1;
                ProbeMisses = 0;
                NextProbeRevision = -1;
                SampleRevision = -1;
                Id = null;
                FirstProbeFrame = LastProbeFrame = 0;
                _screen = default;
            }

            /// <summary>Review (B136): records an empty probe (0 lit and 0 covered pixels) so invisible fires stop retrying.</summary>
            public void AddEmptyScreen()
            {
                ScreenPending = false;
                if (ScreenEmptyCount < MaxEmptyScreenProbes) ScreenEmptyCount++;
            }

            /// <summary>Lane B136: adds one screen probe; the look's screen fields are the medians of the probes so far.</summary>
            public void AddScreen(in FireScreenSample s, float[] scratch)
            {
                ScreenPending = false;
                ScreenEmptyCount = 0;
                if (ScreenCount >= ScreenProbes) return;
                int n = ScreenCount++;
                ScreenMean[n] = s.MeanLum;
                ScreenPeak[n] = s.PeakLum;
                ScreenCoverage[n] = s.Coverage;
                ScreenOpacity[n] = s.Opacity;
                ScreenSmoke[n] = s.SmokeShare;
                ScreenGrey[n] = s.GreyShare;
                ScreenR[n] = s.R;
                ScreenG[n] = s.G;
                ScreenB[n] = s.B;
                ScreenTotal[n] = s.Total;
                int c = ScreenCount;
                _screen = new FireLookMetrics
                {
                    HasScreen = true,
                    ScreenMean = MedianOf(ScreenMean, 0, c, scratch),
                    ScreenPeak = MedianOf(ScreenPeak, 0, c, scratch),
                    ScreenCoverage = MedianOf(ScreenCoverage, 0, c, scratch),
                    ScreenOpacity = MedianOf(ScreenOpacity, 0, c, scratch),
                    ScreenSmoke = MedianOf(ScreenSmoke, 0, c, scratch),
                    ScreenGrey = MedianOf(ScreenGrey, 0, c, scratch),
                    ScreenR = MedianOf(ScreenR, 0, c, scratch),
                    ScreenG = MedianOf(ScreenG, 0, c, scratch),
                    ScreenB = MedianOf(ScreenB, 0, c, scratch),
                    ScreenFlicker = CoefficientOfVariation(ScreenTotal, 0, c),
                    ScreenSamples = c,
                };
                ApplyScreen(ref Current);
            }

            private void ApplyScreen(ref FireMeasuredSize size)
            {
                if (!_screen.HasScreen) return;
                size.HasLook = true;
                CopyScreen(in _screen, ref size.Look);
            }

            internal static void CopyScreen(in FireLookMetrics from, ref FireLookMetrics to)
            {
                to.HasScreen = from.HasScreen;
                to.ScreenMean = from.ScreenMean;
                to.ScreenPeak = from.ScreenPeak;
                to.ScreenCoverage = from.ScreenCoverage;
                to.ScreenOpacity = from.ScreenOpacity;
                to.ScreenSmoke = from.ScreenSmoke;
                to.ScreenGrey = from.ScreenGrey;
                to.ScreenR = from.ScreenR;
                to.ScreenG = from.ScreenG;
                to.ScreenB = from.ScreenB;
                to.ScreenFlicker = from.ScreenFlicker;
                to.ScreenSamples = from.ScreenSamples;
            }

            public void Add(in FireMeasuredSize s, float[] scratch)
            {
                if (SampleCount >= MeasuredSettleSamples) return;
                int n = SampleCount++;
                Radius[n] = s.Radius;
                Height[n] = s.Height;
                OffsetY[n] = s.OffsetY;
                RawHoriz[n] = s.RawHoriz;
                RawSpanY[n] = s.RawSpanY;
                RawMinY[n] = s.RawMinY;
                RawSpanX[n] = s.RawSpanX;
                RawSpanZ[n] = s.RawSpanZ;
                OffsetX[n] = s.OffsetX;
                OffsetZ[n] = s.OffsetZ;
                if (s.HasLook) AnyLook = true;
                MeanLum[n] = s.Look.MeanLum;
                PeakLum[n] = s.Look.PeakLum;
                Opacity[n] = s.Look.Opacity;
                ColorR[n] = s.Look.ColorR;
                ColorG[n] = s.Look.ColorG;
                ColorB[n] = s.Look.ColorB;
                Warmth[n] = s.Look.Warmth;
                SmokeShare[n] = s.Look.SmokeShare;
                Aspect[n] = s.Look.Aspect;
                FlameQuads[n] = s.Look.FlameQuads;
                SmokeQuads[n] = s.Look.SmokeQuads;

                // Median over the most recent MeasuredWindowSize samples (second half once settled, ignoring spawn ramp-up).
                int start = SampleCount > MeasuredWindowSize ? SampleCount - MeasuredWindowSize : 0;
                int count = SampleCount - start;
                float rawHorizMed = MedianOf(RawHoriz, start, count, scratch);
                float rawSpanYMed = MedianOf(RawSpanY, start, count, scratch);
                Current = new FireMeasuredSize
                {
                    Radius = MedianOf(Radius, start, count, scratch),
                    Height = MedianOf(Height, start, count, scratch),
                    OffsetY = MedianOf(OffsetY, start, count, scratch),
                    RawHoriz = rawHorizMed,
                    RawSpanY = rawSpanYMed,
                    RawMinY = MedianOf(RawMinY, start, count, scratch),
                    RawSpanX = MedianOf(RawSpanX, start, count, scratch),
                    RawSpanZ = MedianOf(RawSpanZ, start, count, scratch),
                    OffsetX = MedianOf(OffsetX, start, count, scratch),
                    OffsetZ = MedianOf(OffsetZ, start, count, scratch),
                    HasLook = AnyLook,
                    Look = AnyLook ? new FireLookMetrics
                    {
                        MeanLum = MedianOf(MeanLum, start, count, scratch),
                        PeakLum = MedianOf(PeakLum, start, count, scratch),
                        Opacity = MedianOf(Opacity, start, count, scratch),
                        ColorR = MedianOf(ColorR, start, count, scratch),
                        ColorG = MedianOf(ColorG, start, count, scratch),
                        ColorB = MedianOf(ColorB, start, count, scratch),
                        Warmth = MedianOf(Warmth, start, count, scratch),
                        SmokeShare = MedianOf(SmokeShare, start, count, scratch),
                        Flicker = CoefficientOfVariation(MeanLum, start, count),
                        HeightFlicker = CoefficientOfVariation(RawSpanY, start, count),
                        Aspect = MedianOf(Aspect, start, count, scratch),
                        FlameQuads = Mathf.RoundToInt(MedianOf(FlameQuads, start, count, scratch)),
                        SmokeQuads = Mathf.RoundToInt(MedianOf(SmokeQuads, start, count, scratch)),
                    } : default,
                };
                ApplyScreen(ref Current);
            }

            private static float MedianOf(float[] src, int start, int count, float[] scratch)
            {
                for (int i = 0; i < count; i++) scratch[i] = src[start + i];
                return FireDetector.MedianInPlace(scratch, count);
            }

            private static float CoefficientOfVariation(float[] src, int start, int count)
            {
                if (count < 2) return 0f;
                float sum = 0f;
                for (int i = 0; i < count; i++) sum += src[start + i];
                float mean = sum / count;
                if (mean <= 1e-4f) return 0f;
                float varSum = 0f;
                for (int i = 0; i < count; i++)
                {
                    float d = src[start + i] - mean;
                    varSum += d * d;
                }
                return Mathf.Sqrt(varSum / count) / mean;
            }
        }

        private struct NormalizedProgSize
        {
            public float RadiusPerSxz;
            public float HeightPerSy;
            public float OffsetYPerSy;
            public float RawHorizPerSxz;
            public float RawSpanYPerSy;
            public float RawSpanXPerSxz;
            public float RawSpanZPerSxz;
            public float OffsetXPerSxz;
            public float OffsetZPerSxz;
            public FireLookMetrics Look;
            public bool HasLook;
            public bool Locked;
        }

        private readonly MeasuredSlot[] _measuredPool = new MeasuredSlot[MeasuredPoolCapacity];
        private readonly Dictionary<ushort, int> _measuredByEntry = new Dictionary<ushort, int>(MeasuredPoolCapacity);
        private readonly Dictionary<ushort, NormalizedProgSize> _measuredByProg = new Dictionary<ushort, NormalizedProgSize>(16);
        private readonly float[] _medianScratch = new float[MeasuredSettleSamples];
        private int _measuredPoolUsed;
        private int _stepRevision;
        // Lane B136: the screen probe of the catalogued fires' Classic draws, and the room visit its results belong to.
        private FireScreenProbe? _probe;
        private int _probeGeneration;
        private bool _probeResults;
        private Vector3 _probeCamPos;
        private Vector3 _probeCamFwd;
        private bool _hasProbeCam;
        /// <summary>Lane B136: start probing a fire on screen once its draws have settled this many captures.</summary>
        internal const int ScreenProbeAfterSamples = 6;
        /// <summary>Lane B136: off with <c>--no-fire-screen</c> (the vertex-colour rule then).</summary>
        internal static bool ScreenProbeEnabled = !GameSettings.Flag("no-fire-screen");
        internal int ScreenProbeBatches => _probe?.Batches ?? 0;
        internal int ScreenProbeCount => _probe?.Probes ?? 0;
        internal int ScreenProbeFailures => _probe?.Failures ?? 0;
        internal double ScreenProbeMaxFrameMs => _probe?.MaxFrameMs ?? 0;
        internal int ScreenProbeMaxFrame => _probe?.MaxFrame ?? 0;
        internal double ScreenProbeMaxEnsureMs => _probe?.MaxEnsureMs ?? 0;
        internal double ScreenProbeMaxFlushMs => _probe?.MaxFlushMs ?? 0;
        internal double ScreenProbeMaxPollMs => _probe?.MaxPollMs ?? 0;
        internal double ScreenProbeTotalMs => _probe?.TotalMs ?? 0;
        internal int ScreenProbeWorkFrames => _probe?.WorkFrames ?? 0;
        internal int ScreenProbeLastActiveFrame => _probe?.LastActiveFrame ?? -1;
        internal bool HasScreenProbe => _probe != null;

        private void ReleaseProbe()
        {
            if (_probe != null)
            {
                _probe.Dispose();
                _probe = null;
            }
            _probeResults = false;
            for (int i = 0; i < _measuredPoolUsed; i++)
                if (_measuredPool[i] is { } slot) slot.ScreenPending = false;
        }

        internal void AttachProbeForTest() => _probe ??= new FireScreenProbe();
        /// <summary>
        /// Review (B110): the plug-in reads the live table but has none for this update yet (the room's first frames).
        /// The catalogue waits for it instead of falling back to the old look-based detection for those frames.
        /// </summary>
        private bool _fpPending;
        private static readonly List<FpEntry> NoFpEntries = new List<FpEntry>(0);
        private string? _keyLevel;
        private string _levelKey = "";
        private readonly HiddenCard _card = new HiddenCard();
        private string? _detectLevel;
        private Func<string, bool>? _isOwnCard;
        private EffectDrawView? _cachedDraw;
        private Func<int, string?>? _cachedIdOf;
        private Func<int, uint>? _cachedFxOwnerOf;
        private StateView3D? _cachedWorld;
        private Func<ushort, Transform?>? _cachedActorRootOf;
        private WeaponShownFn? _cachedWeaponShown;
        private Func<ushort, bool>? _cachedWeaponIsShown;
        private WeaponLineFn? _cachedWeaponLine;
        private readonly WeaponFireTracker _weaponFires = new WeaponFireTracker();
        // lane B178: the Classic-sprite mask the effect build last saw (a change asks for a rebuild, so a paused frame
        // never keeps sprites skipped whose flame has gone, nor shows both)
        private readonly ulong[] _builtTaken = new ulong[4];
        /// <summary>Lane B161: count of active battle weapons/gear currently burning with Remastered fire.</summary>
        internal int ActiveWeaponFires => _weaponFires.ActiveWeapons;
        /// <summary>A hidden card not seen for this many captures (about a second at ×1) is the game's again.</summary>
        internal const int HoldCaptures = 30;
        private bool _ui2dAdded;
        private bool _fireRegistered;
        private bool _pyrefliesRegistered;
        private bool _lastFireOn;
        private bool _fireSettingApplied;
        private int _lastDetectRevision = -1;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameHost.Instance != null && Instance == null)
                GameHost.Instance.gameObject.AddComponent<FireRuntime>();
        }

        private void Awake()
        {
            _isOwnCard = IsOwnCard;
            Instance = this;
            Ui2d = new Ui2dOverlay();
            Fire = new FireReplacement();
            Fire.RefreshWeaponFires = RefreshWeaponFiresForFrame;
            Pyreflies = new OpeningPyreflies();
            FieldPyreflies = new FieldPyreflies();
            RegisterReplacements();
            IntroFireSelfTest.Install(this);
            FieldPyreflySelfTest.Install(this);
            TorchBobSelfTest.Install(this);
            FireCensusSelfTest.Install(this);
            LiveLook.Changed += OnLook; // lane B67: the fire follows F7 on the frame of the press
        }
        private static readonly int OnLookSlot = LiveLookProfile.Register("FFXU.LiveLook.Fire");
        private Func<int, string?> GetIdOf(EffectDrawView draw)
        {
            if (!ReferenceEquals(_cachedDraw, draw) || _cachedIdOf == null)
            {
                _cachedDraw = draw;
                _cachedIdOf = draw.IdOf;
            }
            return _cachedIdOf;
        }

        private Func<int, uint> GetFxOwnerOf(EffectDrawView draw)
        {
            if (!ReferenceEquals(_cachedDraw, draw) || _cachedFxOwnerOf == null)
            {
                _cachedDraw = draw;
                _cachedIdOf = draw.IdOf;
                _cachedFxOwnerOf = draw.FxOwner;
            }
            return _cachedFxOwnerOf;
        }

        private Func<ushort, Transform?> GetActorRootOf(StateView3D world)
        {
            if (!ReferenceEquals(_cachedWorld, world) || _cachedActorRootOf == null)
            {
                _cachedWorld = world;
                _cachedActorRootOf = world.ActorRoot;
                _cachedWeaponShown = world.WeaponShown;
                _cachedWeaponIsShown = world.IsWeaponShown;
                _cachedWeaponLine = world.WeaponLine;
            }
            return _cachedActorRootOf;
        }

        /// <summary>Lane B178 (census): the weapon-fire tracker's line per character with weapon fire.</summary>
        internal void DescribeWeaponFires(System.Text.StringBuilder sb) => _weaponFires.Describe(sb);

        /// <summary>
        /// Lane B161: invoked by <see cref="FireReplacement.Tick"/> (execution order 150, immediately after
        /// <see cref="StateView3D"/> has posed interpolated characters/weapons at order 100) so weapon fire
        /// observes new captures and transforms into live weapon space on the exact same rendered frame.
        /// </summary>
        private void RefreshWeaponFiresForFrame()
        {
            if (Fire == null) return;
            var host = GameHost.Instance;
            var snap = host?.View?.Current;
            var world = StateView3D.Instance;
            var effects = EffectsRuntime.Instance;
            bool inBattle = snap != null && snap.World.Battle;
            bool active = FireLook.WeaponFireOn && EffectReplacements.Master && inBattle && world != null && effects?.Draw != null;
            EffectReplacements.SkipWeaponFire = FireLook.WeaponFireOn && EffectReplacements.IsEnabled(FireLook.Setting);
            EffectReplacements.NeedsWeaponFireOwners = active;
            if (!active)
            {
                if (_weaponFires.ActiveWeapons > 0) _weaponFires.Reset();
                EffectReplacements.WeaponFireTaken = null;
                if (NoteTaken(null)) effects?.Draw?.RequestRebuild();
                Fire.UpdateWeaponFires(_weaponFires.ScratchSources, 0);
                return;
            }
            var rootOf = GetActorRootOf(world!);
            _weaponFires.ObserveCapture(effects!.Draw.Capture, effects.Draw.Revision, GetFxOwnerOf(effects.Draw), snap!.Actors, rootOf,
                _cachedWeaponShown, _cachedWeaponLine);
            // lane B276: the trail on blended game time (the characters' blend), held while the game is paused
            var view = host!.View;
            var prev = view.Previous ?? snap;
            var moment = new GameMoment(prev.GameTime, snap.GameTime, view.Alpha,
                snap.World.Paused || snap.Menus.EscMenu || GameStateView.Frozen, view.Cut);
            int n = _weaponFires.EmitSources(rootOf, _weaponFires.ScratchSources, _cachedWeaponShown, _cachedWeaponIsShown,
                Fire.FrameDt, moment, _cachedWeaponLine);
            // lane B178: only the characters whose flame is placed lose their classic sprites (next capture's build)
            EffectReplacements.WeaponFireTaken = _weaponFires.TakenMask;
            if (NoteTaken(_weaponFires.TakenMask)) effects.Draw.RequestRebuild();
            Fire.UpdateWeaponFires(_weaponFires.ScratchSources, n);
        }

        /// <summary>Lane B178: remembers <paramref name="mask"/> (null = none taken); true when it differs from the last.</summary>
        private bool NoteTaken(ulong[]? mask)
        {
            bool changed = false;
            for (int i = 0; i < _builtTaken.Length; i++)
            {
                ulong m = mask != null && i < mask.Length ? mask[i] : 0UL;
                if (_builtTaken[i] != m) { _builtTaken[i] = m; changed = true; }
            }
            return changed;
        }

        private void OnLook(bool classic)
        {
            using (LiveLookProfile.Enter(OnLookSlot))
            {
                SyncFireSetting(force: false);
                if (classic)
                {
                    _detected.Clear();
                    _detectedIds.Clear();
                    _detectedObs.Clear();
                    // Keep settled anchors parked for the current room so F7 Classic -> Remastered restores exact bases,
                    // while releasing the probe's GPU targets and native buffers under Classic.
                    ReleaseProbe();
                    _weaponFires.Reset();
                    EffectReplacements.SkipWeaponFire = false;
                    EffectReplacements.NeedsWeaponFireOwners = false;
                    EffectReplacements.WeaponFireTaken = null;
                    if (NoteTaken(null)) EffectsRuntime.Instance?.Draw?.RequestRebuild();
                    Fire?.SuspendExtraFires();
                    ReleaseAll();
                    _lastDetectRevision = -1;
                    return;
                }
                if (FireLook.On && RemasterRuntime.Effective(UserSettings.Current.RemasteredEffects, false))
                {
                    var effects = EffectsRuntime.Instance;
                    var world = StateView3D.Instance;
                    var host = GameHost.Instance;
                    if (effects?.Draw != null && world != null && host?.Game != null)
                    {
                        var lvl = host.View?.Current?.World.Level;
                        var fpList = FireEntriesFor(host, effects.Draw.Capture.Update, lvl, master: true);
                        StepDetection(lvl, world.MapLevel, true,
                            effects.Draw.Capture, GetIdOf(effects.Draw), effects.Draw.Revision, assumeMaster: true,
                            fpEntries: FireDetector.LegacyDetection ? null : fpList);
                    }
                }
            }
        }

        private void RegisterReplacements()
        {
            if (Fire != null && !_fireRegistered)
            {
                EffectReplacements.Register(FireReplacement.CampfireKey, Fire, FireLook.Setting);
                _fireRegistered = true;
                SyncFireSetting(force: true);
            }
            if (Pyreflies != null && !_pyrefliesRegistered)
            {
                OpeningPyreflies.Register(Pyreflies);
                _pyrefliesRegistered = true;
            }
            if (FieldPyreflies != null && !EffectReplacements.IsDrawFilterRegistered(FieldPyreflies))
                EffectReplacements.RegisterDrawFilter(FieldPyreflies, RemasterRuntime.PyrefliesSetting);
        }

        private void SyncFireSetting(bool force)
        {
            bool on = FireLook.On;
            bool skipWep = FireLook.WeaponFireOn && on;
            EffectReplacements.SkipWeaponFire = skipWep;
            if (!force && _fireSettingApplied && on == _lastFireOn) return;
            _fireSettingApplied = true;
            _lastFireOn = on;
            EffectReplacements.SetEnabled(FireLook.Setting, on);
        }

        private void LateUpdate()
        {
            SyncFireSetting(force: false);

            var effects = EffectsRuntime.Instance;
            var world = StateView3D.Instance;
            if (effects == null || effects.Draw == null || world == null)
            {
                ShowUi2d(false);
                return;
            }

            if (Ui2d != null)
            {
                Ui2d.Sync(effects.Draw.Capture, effects.Draw.Revision, world.TextureRequests);
                ShowUi2d(Ui2d.HasDraws);
            }

            if (Fire != null)
            {
                if (FireLook.On && EffectReplacements.Master) TakeScreenProbes();
                var host = GameHost.Instance;
                var lvl = host?.View?.Current?.World.Level;
                var fpList = FireEntriesFor(host, effects.Draw.Capture.Update, lvl, EffectReplacements.Master);
                StepDetection(lvl, world.MapLevel, host?.Game != null,
                    effects.Draw.Capture, GetIdOf(effects.Draw), effects.Draw.Revision,
                    fpEntries: FireDetector.LegacyDetection ? null : fpList);
            }
        }

        /// <summary>The short room key of <paramref name="level"/>, cut once per room (no string made each frame).</summary>
        private string LevelKeyOf(string? level)
        {
            if (!string.Equals(level, _keyLevel, StringComparison.Ordinal))
            {
                _keyLevel = level;
                _levelKey = FireCatalogue.LevelKeyOf(level);
            }
            return _levelKey;
        }

        /// <summary>
        /// The live field-program entries the catalogue needs this frame. Only a Remastered fire in a catalogued room
        /// reads them: in Classic, with the fire off, or in a room with no catalogued fire, there is nothing to match, so
        /// the plug-in's table is not copied and decoded each frame (an empty list: no fire, every card the game's).
        /// </summary>
        private List<FpEntry>? FireEntriesFor(GameHost? host, uint update, string? level, bool master)
        {
            if (FireDetector.LegacyDetection) return null;
            if (host?.Game is { HasFxFpEntries: true }
                && !(FireLook.On && master && FireCatalogue.HasRoom(LevelKeyOf(level))))
            {
                _hasFpEntries = false;
                _fpPending = false;
                _fpEntries.Clear();
                return NoFpEntries;
            }
            return ReadFpEntries(host, update, level == _detectLevel);
        }

        private List<FpEntry>? ReadFpEntries(GameHost? host, uint update, bool sameRoom)
        {
            _fpPending = false;
            if (host?.Game == null) { _hasFpEntries = false; _fpEntries.Clear(); return null; }
            int len = host.Game.FxFpEntriesInto(update, ref _fpEntryBuf);
            if (len >= 4)
            {
                FpEntry.Decode(_fpEntryBuf, len, _fpEntries);
                _hasFpEntries = true;
                return _fpEntries;
            }
            if (!sameRoom)
            {
                _hasFpEntries = false;
                _fpEntries.Clear();
                _fpPending = host.Game.HasFxFpEntries;
                return null;
            }
            if (!_hasFpEntries) _fpPending = host.Game.HasFxFpEntries;
            return _hasFpEntries ? _fpEntries : null;
        }

        internal void StepDetection(string? level, string? mapLevel, bool gameRunning,
            EffectDrawView.Frame capture, Func<int, string?> idOf, int revision, bool assumeMaster = false,
            IReadOnlyList<FpEntry>? fpEntries = null)
        {
            if (Fire == null) return;
            // EffectsRuntime skips ticking EffectDrawView while world.MapLevel != s.World.Level (map loading), so the
            // capture still holds the previous room's draws until MapLevel catches up and Revision advances.
            bool master = assumeMaster || EffectReplacements.Master;
            bool mapReady = gameRunning && !string.IsNullOrEmpty(level) && mapLevel == level;
            bool sameRoom = mapReady && level == _detectLevel;
            if (!FireLook.On || !master || !sameRoom)
            {
                // Classic, --fire=off, the effects switched to Classic, or another room: every card is the game's.
                // Wipe room anchors only when leaving the room; keep them parked across in-room look toggles.
                _detected.Clear();
                _detectedIds.Clear();
                _detectedObs.Clear();
                if (!sameRoom)
                {
                    Fire.ResetAnchors();
                    _weaponFires.Reset();
                    EffectReplacements.NeedsWeaponFireOwners = false;
                    EffectReplacements.WeaponFireTaken = null;
                    if (NoteTaken(null)) EffectsRuntime.Instance?.Draw?.RequestRebuild();
                    RoomSetupCount = 0;
                    _roomSeenIds.Clear();
                    _fpIdCache.Clear();
                    _measuredByEntry.Clear();
                    _measuredByProg.Clear();
                    _measuredPoolUsed = 0;
                    _hasProbeCam = false;
                    _probeGeneration++;
                    if (!FireLook.On || !master) ReleaseProbe();
                    else _probe?.Reset();
                    FireDetector.ForgetFlicker();
                }
                else
                {
                    if (!FireLook.On || !master)
                    {
                        ReleaseProbe();
                        _weaponFires.Reset();
                        EffectReplacements.NeedsWeaponFireOwners = false;
                        EffectReplacements.WeaponFireTaken = null;
                        if (NoteTaken(null)) EffectsRuntime.Instance?.Draw?.RequestRebuild();
                    }
                    Fire.SuspendExtraFires();
                }
                ReleaseAll();
                if (!mapReady)
                {
                    _detectLevel = null;
                    _lastDetectRevision = revision;
                }
                else
                {
                    _detectLevel = level;
                    if (!FireLook.On || !master) _lastDetectRevision = -1;
                }
            }
            // the plug-in has no live table for this update yet: wait for it (next frame) rather than guess by look
            bool waitForTable = fpEntries == null && _fpPending && !FireDetector.LegacyDetection;
            if (FireLook.On && master && mapReady && _detectLevel == level && _lastDetectRevision != revision && !waitForTable)
            {
                _lastDetectRevision = revision;
                if (fpEntries != null && !FireDetector.LegacyDetection)
                {
                    StepCataloguedFires(level!, fpEntries, capture, idOf, revision);
                }
                else
                {
                    FireDetector.DetectExtraFires(capture, idOf, _detected, _detectedIds, _isOwnCard, _detectedObs);
                    Fire.UpdateExtraFires(_detectedIds, _detectedObs, _detected);
                    HideCards(_detectedIds, revision, capture, idOf);
                }
            }
        }

        internal enum CataloguedKind : byte { Skip, MirroredHalf, Primary }

        private readonly List<CataloguedKind> _entryKinds = new List<CataloguedKind>();

        /// <summary>
        /// Lane B228: the catalogue's per-entry decision, shared by <see cref="StepCataloguedFires"/> and its tests. An entry
        /// is <see cref="CataloguedKind.Skip"/> (no rule, a hero campfire, inactive, hide-only), a
        /// <see cref="CataloguedKind.MirroredHalf"/> (stacks with an earlier entry, so its card is hidden and it spawns
        /// nothing) or a <see cref="CataloguedKind.Primary"/> (one Remastered fire).
        /// </summary>
        internal static void ClassifyCatalogued(string levelKey, IReadOnlyList<FpEntry> entries, List<CataloguedKind> kinds)
        {
            kinds.Clear();
            for (int i = 0; i < entries.Count; i++)
            {
                var e = entries[i];
                var kind = CataloguedKind.Skip;
                if (FireCatalogue.TryMatch(levelKey, e.ProgIndex, out var rule)
                    && rule.Type != FireType.HeroCampfire && e.IsActive && !rule.HideOnly)
                {
                    // General mirrored-half / stacked-cluster rule (e.g. guad03 fireplace fp3/fp4): active entries of the
                    // exact same program within 3.0u are one fire; candles (OneFirePerEntry) never stack.
                    kind = CataloguedKind.Primary;
                    for (int p = 0; p < i; p++)
                    {
                        var prev = entries[p];
                        if (FireCatalogue.StacksWith(in prev, in e, in rule)) { kind = CataloguedKind.MirroredHalf; break; }
                    }
                }
                kinds.Add(kind);
            }
        }

        /// <summary>
        /// Lane B110/B122: 1-for-1 source-based fire replacement from live <c>g_FpData</c> entries matched against
        /// <see cref="FireCatalogue"/>. Anchors every active fire to the game's own transform, measures each fire's
        /// size and vertical base offset from its own Classic draws once per room visit (settling over
        /// <see cref="MeasuredSettleSamples"/> captures, then locking with zero per-frame draw scanning), and hides its
        /// classic card once per visit.
        /// </summary>
        private void StepCataloguedFires(string level, IReadOnlyList<FpEntry> fpEntries,
            EffectDrawView.Frame capture, Func<int, string?> idOf, int revision)
        {
            _detected.Clear();
            _detectedIds.Clear();
            _hideIds.Clear();
            _hideSet.Clear();

            _stepRevision = revision;
            // if the camera moved or turned noticeably, clear queue-reject backoff so newly visible fires probe at once
            var probeCam = StateView3D.ClassicCamera;
            if (probeCam != null)
            {
                var ct = probeCam.transform;
                Vector3 cp = ct.position, cf = ct.forward;
                if (!_hasProbeCam || (cp - _probeCamPos).sqrMagnitude > 4f || Vector3.Dot(cf, _probeCamFwd) < 0.995f)
                {
                    _probeCamPos = cp;
                    _probeCamFwd = cf;
                    _hasProbeCam = true;
                    for (int m = 0; m < _measuredPoolUsed; m++)
                        if (_measuredPool[m] is { } ms) { ms.ProbeMisses = 0; ms.NextProbeRevision = -1; }
                }
            }
            string levelKey = LevelKeyOf(level);
            if (FireCatalogue.HasRoom(levelKey))
            {
                const float PartnerRadiusSq = 6.0f * 6.0f;
                ClassifyCatalogued(levelKey, fpEntries, _entryKinds);
                for (int i = 0; i < fpEntries.Count; i++)
                {
                    var e = fpEntries[i];
                    var kind = _entryKinds[i];
                    if (kind == CataloguedKind.Skip) continue;
                    FireCatalogue.TryMatch(levelKey, e.ProgIndex, out var rule);
                    string id = CachedFpId(levelKey, e.EntryIndex);
                    if (kind == CataloguedKind.MirroredHalf)
                    {
                        if (_hideSet.Add(id)) _hideIds.Add(id);
                        continue;
                    }

                    // no free fire slot: leave the game's own card drawn rather than hide it with nothing in its place
                    if (_detected.Count >= FireDetector.MaxDetected) continue;
                    if (_hideSet.Add(id)) _hideIds.Add(id);

                    string? mirroredId = null;
                    string? extraId1 = null;
                    string? extraId2 = null;
                    for (int q = 0; q < fpEntries.Count; q++)
                    {
                        if (q == i) continue;
                        var other = fpEntries[q];
                        if (!other.IsActive) continue;
                        float d2 = (other.Pos - e.Pos).sqrMagnitude;
                        if (q > i && FireCatalogue.StacksWith(in e, in other, in rule))
                        {
                            mirroredId ??= CachedFpId(levelKey, other.EntryIndex);
                            continue;
                        }
                        if (d2 <= PartnerRadiusSq && FireCatalogue.TryMatch(levelKey, other.ProgIndex, out var otherRule) && otherRule.HideOnly)
                        {
                            string oid = CachedFpId(levelKey, other.EntryIndex);
                            if (_hideSet.Add(oid)) _hideIds.Add(oid);
                            if (extraId1 == null) extraId1 = oid;
                            else if (extraId2 == null && !string.Equals(extraId1, oid, StringComparison.Ordinal)) extraId2 = oid;
                        }
                    }

                    bool hasMeasured = ResolveMeasuredSize(in e, id, mirroredId, extraId1, extraId2, capture, idOf, out var measured, out int slotIdx);
                    if (slotIdx >= 0) QueueScreenProbe(slotIdx, e.Pos, id, mirroredId, extraId1, extraId2, revision);
                    _detectedIds.Add(id);
                    _detected.Add(FireCatalogue.BuildSource(in e, in rule, id, in measured, hasMeasured));
                }
            }

            _probe?.Flush();
            Fire!.UpdateCataloguedFires(_detectedIds, _detected);
            SyncCataloguedHiddenCards(_hideIds, _hideSet, revision);
        }

        /// <summary>
        /// Lane B136: asks for one screen probe of a settling fire's Classic draws (FireScreenProbe): once its draws
        /// have settled <see cref="ScreenProbeAfterSamples"/> captures, one probe per capture, at most a batch's worth
        /// a frame and one batch in flight, until <see cref="ScreenProbes"/> came back. Never in Classic (the
        /// catalogue only steps under the Remastered fire look).
        /// </summary>
        private void QueueScreenProbe(int slotIdx, Vector3 pos, string id, string? mirroredId,
            string? extraId1, string? extraId2, int revision)
        {
            var slot = _measuredPool[slotIdx];
            if (slot == null || slot.ScreenDone) return;
            // a probe whose batch timed out or was dropped never comes back: ask again after the timeout window
            if (slot.ScreenPending && Time.frameCount - slot.LastProbeFrame > FireScreenProbe.ReadbackTimeoutFrames) slot.ScreenPending = false;
            if (slot.ScreenPending || slot.ProbeRevision == revision || revision < slot.NextProbeRevision) return;
            if (slot.SampleCount < ScreenProbeAfterSamples || !ScreenProbeEnabled) return;
            var view = EffectsRuntime.Instance?.Draw;
            var camera = StateView3D.ClassicCamera;
            if (view == null || camera == null) return;
            // cheap behind-camera reject before scanning all capture draws and copying vertices
            var camT = camera.transform;
            float margin = Mathf.Max(Mathf.Max(slot.Current.Radius, slot.Current.Height), Mathf.Max(slot.Current.RawSpanX, slot.Current.RawSpanZ) * 0.5f) + 8f;
            if (Vector3.Dot(pos - camT.position, camT.forward) < -margin)
            {
                BackoffProbe(slot, revision);
                return;
            }
            if (_probe == null)
            {
                if (!FireScreenProbe.Supported) return;
                _probe = new FireScreenProbe();
                // allocate mesh and render targets on this frame; start drawing batches on the next frame
                _probe.WarmUp();
                return;
            }
            if (!_probe.ResourcesReady) { _probe.WarmUp(); return; }
            if (_probe.Busy || _probe.Queued >= FireScreenProbe.MaxTiles) return;
            if (!_probe.Queue(view, GetIdOf(view), id, mirroredId, camera, slotIdx, _probeGeneration, extraId1, extraId2))
            {
                BackoffProbe(slot, revision);
                return;
            }
            slot.ProbeMisses = 0;
            slot.NextProbeRevision = -1;
            slot.ScreenPending = true;
            slot.ProbeRevision = revision;
            slot.Id = id;
            if (slot.FirstProbeFrame == 0) slot.FirstProbeFrame = Time.frameCount;
            slot.LastProbeFrame = Time.frameCount;
        }

        private static void BackoffProbe(MeasuredSlot slot, int revision)
        {
            slot.ProbeRevision = revision;
            if (slot.ProbeMisses < 8) slot.ProbeMisses++;
            // exponential backoff up to ~60 captures (~2s at 30 Hz); cleared as soon as the camera moves or turns
            int wait = Math.Min(60, 1 << Math.Min(6, slot.ProbeMisses));
            slot.NextProbeRevision = revision + wait;
        }

        /// <summary>Lane B136: hands the probes that came back to their fires (this room visit's only).</summary>
        private void TakeScreenProbes()
        {
            if (_probe == null) return;
            _probe.Poll();
            while (_probe.TryTake(out int key, out int generation, out var sample))
            {
                if (generation != _probeGeneration || (uint)key >= (uint)_measuredPoolUsed) continue;
                var slot = _measuredPool[key];
                if (slot == null) continue;
                if (sample.LitPixels == 0 && sample.CoveredPixels == 0) { slot.AddEmptyScreen(); continue; }
                slot.AddScreen(in sample, _medianScratch);
                _probeResults = true;
                if (_measuredByProg.TryGetValue(slot.ProgIndex, out var prog))
                {
                    MeasuredSlot.CopyScreen(in slot.Current.Look, ref prog.Look);
                    prog.HasLook = true;
                    _measuredByProg[slot.ProgIndex] = prog;
                }
                if (slot.ScreenLocked)
                {
                    var l = slot.Current.Look;
                    Debug.Log(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                        "ffxu fire-screen: {0} measured in frames {1}-{2} ({3} probes): mean {4:F3} peak {5:F3} cover {6:F3} "
                        + "op {7:F3} smoke {8:F3} grey {9:F3} hue {10:F2}/{11:F2}/{12:F2} flicker {13:F3}",
                        slot.Id, slot.FirstProbeFrame, slot.LastProbeFrame, l.ScreenSamples, l.ScreenMean, l.ScreenPeak,
                        l.ScreenCoverage, l.ScreenOpacity, l.ScreenSmoke, l.ScreenGrey, l.ScreenR, l.ScreenG, l.ScreenB,
                        l.ScreenFlicker));
                }
            }
            // a probe changed a fire's look: build the fires again from the capture shown (also while paused)
            if (_probeResults) { _probeResults = false; _lastDetectRevision = -1; }
        }

        private string CachedFpId(string levelKey, ushort entryIndex)
        {
            if (!_fpIdCache.TryGetValue(entryIndex, out string? id))
                _fpIdCache[entryIndex] = id = $"{levelKey}-fp{entryIndex}";
            return id;
        }

        private bool ResolveMeasuredSize(in FpEntry e, string id, string? mirroredId, string? extraId1, string? extraId2,
            EffectDrawView.Frame capture, Func<int, string?> idOf, out FireMeasuredSize size, out int slotIdx)
        {
            MeasuredSlot? slot = null;
            if (_measuredByEntry.TryGetValue(e.EntryIndex, out slotIdx))
            {
                slot = _measuredPool[slotIdx];
            }
            else if (_measuredPoolUsed < MeasuredPoolCapacity)
            {
                slotIdx = _measuredPoolUsed++;
                slot = _measuredPool[slotIdx] ?? (_measuredPool[slotIdx] = new MeasuredSlot());
                slot.Reset();
                slot.ProgIndex = e.ProgIndex;
                _measuredByEntry[e.EntryIndex] = slotIdx;
            }
            else slotIdx = -1;

            if (slot != null && slot.SampleCount < MeasuredSettleSamples && slot.SampleRevision != _stepRevision
                && FireDetector.MeasureCataloguedFire(capture, idOf, id, e.Pos, out var sample, mirroredId, extraId1, extraId2))
            {
                slot.SampleRevision = _stepRevision;
                slot.Add(in sample, _medianScratch);
                float sXZ = Mathf.Max(0.02f, (Mathf.Abs(e.Scale.x) + Mathf.Abs(e.Scale.z)) * 0.5f);
                float sY = Mathf.Max(0.02f, Mathf.Abs(e.Scale.y));
                bool lockedNow = slot.SampleCount >= MeasuredSettleSamples;
                if (!_measuredByProg.TryGetValue(e.ProgIndex, out var existing) || !existing.Locked || lockedNow
                    || (slot.Current.Look.HasScreen && !existing.Look.HasScreen))
                {
                    _measuredByProg[e.ProgIndex] = new NormalizedProgSize
                    {
                        RadiusPerSxz = slot.Current.Radius / sXZ,
                        HeightPerSy = slot.Current.Height / sY,
                        OffsetYPerSy = slot.Current.OffsetY / sY,
                        RawHorizPerSxz = slot.Current.RawHoriz / sXZ,
                        RawSpanYPerSy = slot.Current.RawSpanY / sY,
                        RawSpanXPerSxz = slot.Current.RawSpanX / sXZ,
                        RawSpanZPerSxz = slot.Current.RawSpanZ / sXZ,
                        OffsetXPerSxz = slot.Current.OffsetX / sXZ,
                        OffsetZPerSxz = slot.Current.OffsetZ / sXZ,
                        Look = slot.Current.Look,
                        HasLook = slot.Current.HasLook,
                        Locked = lockedNow,
                    };
                }
            }

            if (slot != null && slot.SampleCount > 0)
            {
                size = slot.Current;
                if (!size.Look.HasScreen && _measuredByProg.TryGetValue(e.ProgIndex, out var sib) && sib.Look.HasScreen)
                {
                    size.HasLook = true;
                    MeasuredSlot.CopyScreen(in sib.Look, ref size.Look);
                }
                return true;
            }

            if (_measuredByProg.TryGetValue(e.ProgIndex, out var prog))
            {
                float sXZ = Mathf.Max(0.02f, (Mathf.Abs(e.Scale.x) + Mathf.Abs(e.Scale.z)) * 0.5f);
                float sY = Mathf.Max(0.02f, Mathf.Abs(e.Scale.y));
                size = new FireMeasuredSize
                {
                    Radius = prog.RadiusPerSxz * sXZ,
                    Height = prog.HeightPerSy * sY,
                    OffsetY = prog.OffsetYPerSy * sY,
                    RawHoriz = prog.RawHorizPerSxz * sXZ,
                    RawSpanY = prog.RawSpanYPerSy * sY,
                    RawMinY = e.Pos.y + prog.OffsetYPerSy * sY,
                    RawSpanX = prog.RawSpanXPerSxz * sXZ,
                    RawSpanZ = prog.RawSpanZPerSxz * sXZ,
                    OffsetX = prog.OffsetXPerSxz * sXZ,
                    OffsetZ = prog.OffsetZPerSxz * sXZ,
                    Look = prog.Look,
                    HasLook = prog.HasLook,
                };
                return true;
            }

            size = default;
            return false;
        }

        /// <summary>Lane B122/B131: reads the current Classic-draw measurement for <paramref name="entryIndex"/> (with prog-sibling fallback for culled entries).</summary>
        /// <summary>
        /// Lane B136, for the census: fires of this visit whose draws have settled but whose screen probes are not all
        /// back yet.
        /// </summary>
        internal int ScreenUnsettled
        {
            get
            {
                if (!ScreenProbeEnabled || !FireScreenProbe.Supported) return 0;
                int n = 0;
                for (int i = 0; i < _measuredPoolUsed; i++)
                    if (_measuredPool[i] is { } slot && slot.SampleCount >= ScreenProbeAfterSamples && !slot.ScreenDone) n++;
                return n;
            }
        }

        /// <summary>Lane B136: the screen probes a fire got this visit and the frames they were drawn in.</summary>
        internal bool TryGetScreenProbes(ushort entryIndex, out int probes, out int firstFrame, out int lastFrame)
        {
            probes = firstFrame = lastFrame = 0;
            if (!_measuredByEntry.TryGetValue(entryIndex, out int slotIdx) || _measuredPool[slotIdx] is not { } slot) return false;
            probes = slot.ScreenCount;
            firstFrame = slot.FirstProbeFrame;
            lastFrame = slot.LastProbeFrame;
            return true;
        }

        internal bool TryGetMeasuredSize(ushort entryIndex, out FireMeasuredSize size, out int samples, ushort progIndex = ushort.MaxValue, in FpEntry entry = default)
        {
            if (_measuredByEntry.TryGetValue(entryIndex, out int slotIdx))
            {
                var slot = _measuredPool[slotIdx];
                if (slot != null && slot.SampleCount > 0)
                {
                    size = slot.Current;
                    samples = slot.SampleCount;
                    return true;
                }
            }
            if (progIndex != ushort.MaxValue && _measuredByProg.TryGetValue(progIndex, out var prog))
            {
                float sXZ = Mathf.Max(0.02f, (Mathf.Abs(entry.Scale.x) + Mathf.Abs(entry.Scale.z)) * 0.5f);
                float sY = Mathf.Max(0.02f, Mathf.Abs(entry.Scale.y));
                size = new FireMeasuredSize
                {
                    Radius = prog.RadiusPerSxz * sXZ,
                    Height = prog.HeightPerSy * sY,
                    OffsetY = prog.OffsetYPerSy * sY,
                    RawHoriz = prog.RawHorizPerSxz * sXZ,
                    RawSpanY = prog.RawSpanYPerSy * sY,
                    RawMinY = entry.Pos.y + prog.OffsetYPerSy * sY,
                    Look = prog.Look,
                    HasLook = prog.HasLook,
                };
                samples = 0;
                return true;
            }
            size = default;
            samples = 0;
            return false;
        }

        private void SyncCataloguedHiddenCards(List<string> hideIds, HashSet<string> hideSet, int revision)
        {
            if (_hidden.Count > 0)
            {
                _release.Clear();
                foreach (var pair in _hidden)
                    if (!hideSet.Contains(pair.Key)) _release.Add(pair.Key);
                for (int i = 0; i < _release.Count; i++) Release(_release[i]);
            }
            for (int i = 0; i < hideIds.Count; i++)
            {
                string id = hideIds[i];
                if (!_hidden.ContainsKey(id))
                {
                    if (EffectReplacements.IsRegistered(id)) continue;
                    EffectReplacements.Register(id, _card, FireLook.Setting);
                    RoomSetupCount++;
                    _roomSeenIds.Add(id);
                    Debug.Log($"ffxu fire: {id} is a Remastered fire (source-catalogued), the game's card hidden ({_hidden.Count + 1} in the room)");
                }
                _hidden[id] = revision;
            }
        }

        /// <summary>Whether <paramref name="id"/> is a detected card this runtime owns in this room (hidden, active, or parked).</summary>
        private bool IsOwnCard(string id) => _hidden.ContainsKey(id) || (Fire != null && (Fire.HasTracked(id) || Fire.HasParked(id)));

        /// <summary>
        /// Registers each newly detected fire's id, so <c>EffectDrawView</c> skips the game's card from the next
        /// capture on, and gives back cards that were evicted at cap or now draw non-fire geometry. A fire whose draws
        /// simply disappeared (e.g. game-camera pan/cut) parks its anchor and keeps its hidden-card registration while
        /// absent (0 draws) so returning into view restores the locked fire with zero re-set-up and zero flicker.
        /// </summary>
        private void HideCards(List<string> ids, int revision, EffectDrawView.Frame capture, Func<int, string?> idOf)
        {
            if (Fire != null && _hidden.Count > 0)
            {
                _release.Clear();
                _keepParked.Clear();
                bool needPresent = false;
                foreach (var pair in _hidden)
                {
                    if (Fire.HasTracked(pair.Key)) continue;
                    if (FireDetector.LegacyDetection || !Fire.HasParked(pair.Key))
                        _release.Add(pair.Key);
                    else
                        needPresent = true;
                }
                if (needPresent)
                {
                    _presentIds.Clear();
                    for (int i = 0; i < capture.Draws.Count; i++)
                    {
                        var d = capture.Draws[i];
                        if (d.Pass != EffectDrawView.PassMain || d.VisibleVertices == 0) continue;
                        string? pid = idOf(i);
                        if (pid != null) _presentIds.Add(pid);
                    }
                    foreach (var pair in _hidden)
                    {
                        if (Fire.HasTracked(pair.Key) || !Fire.HasParked(pair.Key)) continue;
                        if (_presentIds.Contains(pair.Key))
                        {
                            // Still drawing in the capture, yet no longer detected as a fire: release immediately.
                            Fire.ForgetParked(pair.Key);
                            _release.Add(pair.Key);
                        }
                        else
                        {
                            // Absent from capture (culled during camera pan/cut): keep registration alive for the visit.
                            _keepParked.Add(pair.Key);
                        }
                    }
                }
                for (int i = 0; i < _release.Count; i++) Release(_release[i]);
                for (int i = 0; i < _keepParked.Count; i++) _hidden[_keepParked[i]] = revision;
            }
            for (int i = 0; i < ids.Count; i++)
            {
                string id = ids[i];
                if (Fire != null && !Fire.HasTracked(id)) continue;
                if (!_hidden.ContainsKey(id))
                {
                    // never take over a key someone else registered (the campfire, the opening's pyreflies)
                    if (EffectReplacements.IsRegistered(id)) continue;
                    EffectReplacements.Register(id, _card, FireLook.Setting);
                    RoomSetupCount++;
                    _roomSeenIds.Add(id);
                    Debug.Log($"ffxu fire: {id} is a Remastered fire, the game's card hidden ({_hidden.Count + 1} in the room)");
                }
                _hidden[id] = revision;
            }
            _release.Clear();
            foreach (var pair in _hidden)
                if (revision - pair.Value > HoldCaptures) _release.Add(pair.Key);
            for (int i = 0; i < _release.Count; i++) Release(_release[i]);
        }

        private void Release(string id)
        {
            _hidden.Remove(id);
            if (ReferenceEquals(EffectReplacements.Find(id), _card)) EffectReplacements.Unregister(id);
        }

        private void ReleaseAll()
        {
            if (_hidden.Count == 0) return;
            _release.Clear();
            foreach (var pair in _hidden) _release.Add(pair.Key);
            for (int i = 0; i < _release.Count; i++) Release(_release[i]);
        }

        /// <summary>Hidden-card count, for the checks.</summary>
        internal int HiddenCards => _hidden.Count;
        /// <summary>Lane B110: total fire card set-ups performed during the current room visit (target: == RoomUniqueFireCount).</summary>
        internal int RoomSetupCount { get; private set; }
        /// <summary>Lane B110: distinct fire ids set up during the current room visit.</summary>
        internal int RoomUniqueFireCount => _roomSeenIds.Count;
        /// <summary>Lane B110: distinct fire ids seen in the current room visit (for census reporting).</summary>
        internal IReadOnlyCollection<string> RoomSeenIds => _roomSeenIds;
        /// <summary>Lane B110: newest decoded <c>g_FpData</c> entries for the current room (for census reporting).</summary>
        internal IReadOnlyList<FpEntry> LiveFpEntries => _fpEntries;
        internal IReadOnlyList<string> DetectedIds => _detectedIds;
        internal IReadOnlyList<FireSource> DetectedSources => _detected;

        internal void InitForTest()
        {
            _isOwnCard = IsOwnCard;
            Fire ??= new FireReplacement();
        }

        internal void DisposeForTest()
        {
            _probe?.Dispose();
            _probe = null;
            ReleaseAll();
            Fire?.Dispose();
            Fire = null;
        }

        /// <summary>
        /// What a detected fire's id is registered with: nothing of its own to draw (the flames are
        /// <see cref="FireReplacement"/>'s extra fires); its registration only makes the game's card skipped.
        /// Shared by every detected id, so unregistering one never disposes anything.
        /// </summary>
        private sealed class HiddenCard : EffectReplacement
        {
            public override string Describe() => "the game's brazier card hidden under a Remastered fire";
        }

        private void ShowUi2d(bool on)
        {
            if (Ui2d == null || on == _ui2dAdded) return;
            if (on) LookPasses.Add(Ui2d.RenderPass);
            else LookPasses.Remove(Ui2d.RenderPass);
            _ui2dAdded = on;
        }

        private void OnDestroy()
        {
            LiveLook.Changed -= OnLook;
            ShowUi2d(false);
            if (_pyrefliesRegistered)
            {
                _pyrefliesRegistered = false;
                OpeningPyreflies.Unregister();
            }
            Pyreflies?.Dispose();
            Pyreflies = null;
            if (FieldPyreflies != null)
            {
                EffectReplacements.UnregisterDrawFilter(FieldPyreflies);
                FieldPyreflies.Dispose();
                FieldPyreflies = null;
            }
            ReleaseAll();
            if (_fireRegistered)
            {
                _fireRegistered = false;
                EffectReplacements.Unregister(FireReplacement.CampfireKey);
            }
            Fire?.Dispose();
            Fire = null;
            _probe?.Dispose();
            _probe = null;
            Ui2d?.Dispose();
            Ui2d = null;
            if (Instance == this) Instance = null;
        }
    }
}
