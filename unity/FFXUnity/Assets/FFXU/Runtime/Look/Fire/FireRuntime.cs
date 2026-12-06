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

            public void Reset()
            {
                SampleCount = 0;
                AnyLook = false;
                Current = default;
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
            public FireLookMetrics Look;
            public bool HasLook;
            public bool Locked;
        }

        private readonly MeasuredSlot[] _measuredPool = new MeasuredSlot[MeasuredPoolCapacity];
        private readonly Dictionary<ushort, int> _measuredByEntry = new Dictionary<ushort, int>(MeasuredPoolCapacity);
        private readonly Dictionary<ushort, NormalizedProgSize> _measuredByProg = new Dictionary<ushort, NormalizedProgSize>(16);
        private readonly float[] _medianScratch = new float[MeasuredSettleSamples];
        private int _measuredPoolUsed;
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
            Pyreflies = new OpeningPyreflies();
            RegisterReplacements();
            IntroFireSelfTest.Install(this);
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
                    // Keep settled anchors parked for the current room so F7 Classic -> Remastered restores exact bases.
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
        }

        private void SyncFireSetting(bool force)
        {
            bool on = FireLook.On;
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
                    RoomSetupCount = 0;
                    _roomSeenIds.Clear();
                    _fpIdCache.Clear();
                    _measuredByEntry.Clear();
                    _measuredByProg.Clear();
                    _measuredPoolUsed = 0;
                }
                else Fire.SuspendExtraFires();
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

            string levelKey = LevelKeyOf(level);
            if (FireCatalogue.HasRoom(levelKey))
            {
                for (int i = 0; i < fpEntries.Count; i++)
                {
                    var e = fpEntries[i];
                    if (!FireCatalogue.TryMatch(levelKey, e.ProgIndex, out var rule)) continue;
                    if (rule.Type == FireType.HeroCampfire) continue; // handled by FireReplacement's CampfireKey
                    if (!e.IsActive) continue;

                    string id = CachedFpId(levelKey, e.EntryIndex);

                    if (rule.HideOnly)
                    {
                        if (_hideSet.Add(id)) _hideIds.Add(id);
                        continue;
                    }

                    // General mirrored-half / stacked-cluster rule (e.g. guad03 fireplace fp3/fp4, guad06 sconces):
                    // active entries of the exact same program sitting within 3.0u of each other belong to one single
                    // fire; hide all their cards and spawn one Remastered fire instead of doubling.
                    bool mirroredHalf = false;
                    for (int p = 0; p < i; p++)
                    {
                        var prev = fpEntries[p];
                        if (prev.ProgIndex == e.ProgIndex && prev.IsActive
                            && (prev.Pos - e.Pos).sqrMagnitude < 3.0f * 3.0f)
                        {
                            mirroredHalf = true;
                            break;
                        }
                    }
                    if (mirroredHalf)
                    {
                        if (_hideSet.Add(id)) _hideIds.Add(id);
                        continue;
                    }

                    // no free fire slot: leave the game's own card drawn rather than hide it with nothing in its place
                    if (_detected.Count >= FireDetector.MaxDetected) continue;
                    if (_hideSet.Add(id)) _hideIds.Add(id);

                    string? mirroredId = null;
                    for (int q = i + 1; q < fpEntries.Count; q++)
                    {
                        var next = fpEntries[q];
                        if (next.ProgIndex == e.ProgIndex && next.IsActive
                            && (next.Pos - e.Pos).sqrMagnitude < 3.0f * 3.0f)
                        {
                            mirroredId = CachedFpId(levelKey, next.EntryIndex);
                            break;
                        }
                    }

                    bool hasMeasured = ResolveMeasuredSize(in e, id, mirroredId, capture, idOf, out var measured);
                    _detectedIds.Add(id);
                    _detected.Add(FireCatalogue.BuildSource(in e, in rule, id, in measured, hasMeasured));
                }
            }

            Fire!.UpdateCataloguedFires(_detectedIds, _detected);
            SyncCataloguedHiddenCards(_hideIds, _hideSet, revision);
        }

        private string CachedFpId(string levelKey, ushort entryIndex)
        {
            if (!_fpIdCache.TryGetValue(entryIndex, out string? id))
                _fpIdCache[entryIndex] = id = $"{levelKey}-fp{entryIndex}";
            return id;
        }

        private bool ResolveMeasuredSize(in FpEntry e, string id, string? mirroredId,
            EffectDrawView.Frame capture, Func<int, string?> idOf, out FireMeasuredSize size)
        {
            MeasuredSlot? slot = null;
            if (_measuredByEntry.TryGetValue(e.EntryIndex, out int slotIdx))
            {
                slot = _measuredPool[slotIdx];
            }
            else if (_measuredPoolUsed < MeasuredPoolCapacity)
            {
                slotIdx = _measuredPoolUsed++;
                slot = _measuredPool[slotIdx] ?? (_measuredPool[slotIdx] = new MeasuredSlot());
                slot.Reset();
                _measuredByEntry[e.EntryIndex] = slotIdx;
            }

            if (slot != null && slot.SampleCount < MeasuredSettleSamples
                && FireDetector.MeasureCataloguedFire(capture, idOf, id, e.Pos, out var sample, mirroredId))
            {
                slot.Add(in sample, _medianScratch);
                float sXZ = Mathf.Max(0.02f, (Mathf.Abs(e.Scale.x) + Mathf.Abs(e.Scale.z)) * 0.5f);
                float sY = Mathf.Max(0.02f, Mathf.Abs(e.Scale.y));
                bool lockedNow = slot.SampleCount >= MeasuredSettleSamples;
                if (!_measuredByProg.TryGetValue(e.ProgIndex, out var existing) || !existing.Locked || lockedNow)
                {
                    _measuredByProg[e.ProgIndex] = new NormalizedProgSize
                    {
                        RadiusPerSxz = slot.Current.Radius / sXZ,
                        HeightPerSy = slot.Current.Height / sY,
                        OffsetYPerSy = slot.Current.OffsetY / sY,
                        RawHorizPerSxz = slot.Current.RawHoriz / sXZ,
                        RawSpanYPerSy = slot.Current.RawSpanY / sY,
                        Look = slot.Current.Look,
                        HasLook = slot.Current.HasLook,
                        Locked = lockedNow,
                    };
                }
            }

            if (slot != null && slot.SampleCount > 0)
            {
                size = slot.Current;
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
                    Look = prog.Look,
                    HasLook = prog.HasLook,
                };
                return true;
            }

            size = default;
            return false;
        }

        /// <summary>Lane B122/B131: reads the current Classic-draw measurement for <paramref name="entryIndex"/> (with prog-sibling fallback for culled entries).</summary>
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
                        if (d.Pass != EffectDrawView.PassMain || d.Vertices == 0) continue;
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
            ReleaseAll();
            if (_fireRegistered)
            {
                _fireRegistered = false;
                EffectReplacements.Unregister(FireReplacement.CampfireKey);
            }
            Fire?.Dispose();
            Fire = null;
            Ui2d?.Dispose();
            Ui2d = null;
            if (Instance == this) Instance = null;
        }
    }
}
