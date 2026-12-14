// FFXU (lane B331, light-flicker-1x): zero-allocation runtime rule that identifies flickering light field programs
// in any room so AlwaysAtOne can play them at 1x without a per-room hand list.
#nullable enable
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace FFXU.Runtime.Effects
{
    /// <summary>
    /// Lane B331: classifies static map field-program effects (<c>&lt;level&gt;-fp&lt;n&gt;</c>) in the current room
    /// as flickering lights by observing their captures over time.
    /// <para>A flickering light is a statically placed field program (never a <c>magic-*</c> battle spell, an unowned
    /// draw, or an effect with <c>PlacedByMatrix</c> flags <c>0x10f</c> stuck to a character/object or placed by field
    /// script) that draws predominantly additive light geometry, is not a room-wide flat water sheet, stays stationary
    /// in world space, and loops/oscillates in emitted brightness (at least <see cref="MinReversals"/> confirmed
    /// up/down reversals with CV &gt;= <see cref="MinCv"/>).</para>
    /// <para>Two paths qualify:</para>
    /// <list type="bullet">
    /// <item><b>Path 1 (persistent stationary light draw)</b>: owns at least one persistent additive draw with stable
    /// vertex count whose per-vertex mean emitted luminance oscillates while its centroid and size stay stationary
    /// (e.g., <c>mtgz07</c> crystal-mushroom glows, <c>bsyt03</c>/<c>bsyt04</c> temple candles, <c>slik04</c> lamps,
    /// <c>bvyt09</c>/<c>bvyt11</c> temple lights, <c>klyt05</c> lanterns, <c>guad03</c> glows).</item>
    /// <item><b>Path 2 (compact stationary additive emitter)</b>: a compact (&lt;= <see cref="MaxCompactEmitterSize"/>
    /// world units) stationary additive emitter whose combined emitted brightness oscillates (e.g., multi-particle
    /// braziers/torches in Classic look).</item>
    /// </list>
    /// <para>Pre-allocated and zero-allocation per capture once constructed.</para>
    /// </summary>
    internal sealed class FlickerLightClassifier
    {
        internal const int MaxEffects = 128;
        internal const int MaxDraws = 512;

        /// <summary>Minimum captures observed before classifying a draw or effect (rejects transient one-shots).</summary>
        internal const int MinSamples = 10;
        /// <summary>Minimum per-draw luminance coefficient of variation (std / mean) to count as visibly flickering (rejects static glows, subtle 3-5% breathing, and constant-brightness water).</summary>
        internal const double MinCv = 0.06;
        /// <summary>Minimum combined effect luminance CV (rejects steady multi-draw effects such as Save Spheres where one faint sub-draw oscillates).</summary>
        internal const double MinEffCv = 0.035;
        /// <summary>Minimum peak-to-trough swing relative to mean luminance (rejects tiny quantization jitter).</summary>
        internal const double MinPeakSwingRatio = 0.15;
        /// <summary>Minimum confirmed luminance direction reversals (proves oscillation/looping, rejects monotonic story fades).</summary>
        internal const int MinReversals = 2;
        /// <summary>Maximum per-update centroid step (world units) for a persistent stationary light draw.</summary>
        internal const float MaxDrawStep = 0.5f;
        /// <summary>Maximum total centroid drift (world units) for a persistent stationary light draw.</summary>
        internal const float MaxDrawDrift = 1.5f;
        /// <summary>Base maximum bounding-size drift (world units) for a persistent stationary light draw (rejects expanding ripples).</summary>
        internal const float MaxDrawSizeDriftBase = 2.0f;
        /// <summary>Fractional size drift allowance relative to initial draw size, capped at <see cref="MaxDrawSizeDriftCap"/>.</summary>
        internal const float MaxDrawSizeDriftRatio = 0.10f;
        internal const float MaxDrawSizeDriftCap = 8.0f;
        /// <summary>Minimum bounding size (world units) for a single draw (rejects zero-size degenerate or culled quads).</summary>
        internal const float MinDrawSize = 0.5f;
        /// <summary>Maximum bounding size (world units) for a single draw (rejects sky-scale or uninitialized far-coordinate draws).</summary>
        internal const float MaxDrawSize = 2000.0f;
        /// <summary>Coordinate ceiling per axis (world units) beyond which a draw is treated as uninitialized far-plane noise.</summary>
        internal const float MaxCoord = 50000.0f;
        /// <summary>Compact emitter size ceiling (world units) for Path 2 (multi-particle stationary candles/lamps/braziers).</summary>
        internal const float MaxCompactEmitterSize = 32.0f;
        /// <summary>Maximum per-update centroid step (world units) for Path 2 compact emitters (rejects fast particle streams).</summary>
        internal const float MaxCompactEmitterStep = 1.0f;
        /// <summary>Maximum total centroid drift (world units) for Path 2 compact emitters.</summary>
        internal const float MaxCompactEmitterDriftCap = 1.5f;
        /// <summary>Vertical span ceiling identifying a flat horizontal plane (water sheets, dock ripples, or floor light pools).</summary>
        internal const float FlatWaterMaxY = 1.0f;
        /// <summary>Horizontal span floor above which any flat horizontal draw is treated as a water/reflection sheet (no lamp pool is this wide).</summary>
        internal const float FlatWaterMinXZ = 80.0f;
        /// <summary>Minimum horizontal span for an animated/drifting flat horizontal draw (UV-scrolling or moving vertices) to count as a water ripple ring.</summary>
        internal const float FlatRippleMinXZ = 4.0f;
        /// <summary>Minimum mean emitted luminance to avoid classifying zero/invisible draws.</summary>
        internal const double MinMeanLum = 1e-4;
        /// <summary>Age (in observed captures) after which an absent unqualified transient draw slot may be recycled.</summary>
        private const int StaleDrawAge = 30;
        /// <summary>Samples after which a purely non-additive or purely flat-water effect is permanently disqualified to avoid per-frame vertex scans.</summary>
        private const int DisqualifySamples = 15;
        /// <summary>Samples (~6 game seconds at 30 Hz) after which an active effect that still has not qualified is permanently disqualified so steady-state vertex scanning drops to zero.</summary>
        private const int SettleDisqualifySamples = 180;
        /// <summary>Maximum vertices sampled per draw during warmup classification (bounds per-draw scan cost on 1000+ vertex meshes).</summary>
        private const int MaxSampledVerts = 64;

        private struct DrawSlot
        {
            public ulong Key;
            public int Nth;
            public int EffectIndex;
            public int LastEpoch;
            public int Samples;
            public int FirstVerts, MaxVertDelta;
            public int AddCount, NonAddCount, FlatWaterCount, FlatHorizCount;
            public Vector3 FirstCentroid, PrevCentroid;
            public float FirstSize, MinSize, MaxSize, MaxDrift, MaxStep, MaxSizeDrift, MaxSpanXZ;
            public double LumSum, LumSqSum, LumMin, LumMax, AnchorLum;
            public double FirstUvSum;
            public bool HasFirstUv, UvChanged, HasFarCoord;
            public int TrendDir, Reversals;
            public bool Qualified;
        }

        private struct EffectSlot
        {
            public string Id;
            public int Samples;
            public int AddDraws, NonAddDraws, FlatWaterDraws, FlatHorizDraws;
            public Vector3 FirstCentroid, PrevCentroid;
            public float FirstSize, MaxSize, MaxDrift, MaxStep;
            public double LumSum, LumSqSum, LumMin, LumMax, AnchorLum;
            public int TrendDir, Reversals;
            public bool HasFrameBuffer;
            public bool HasFarCoord;
            public bool HasFlatRipple;
            public bool HasQualifiedDraw;
            public bool Flickering;
            public bool Disqualified;
        }

        private struct FrameAccum
        {
            public int Epoch;
            public int Draws, AddDraws, NonAddDraws, FlatWaterDraws, FlatHorizDraws;
            public int Verts;
            public Vector3 SumP, MinP, MaxP;
            public double Lum;
        }

        private readonly EffectSlot[] _effects = new EffectSlot[MaxEffects];
        private readonly DrawSlot[] _draws = new DrawSlot[MaxDraws];
        private readonly FrameAccum[] _accum = new FrameAccum[MaxEffects];
        private readonly Dictionary<string, int> _effectMap = new Dictionary<string, int>(MaxEffects, StringComparer.Ordinal);
        private readonly Dictionary<(ulong, int), int> _drawMap = new Dictionary<(ulong, int), int>(MaxDraws * 2);
        private readonly Dictionary<ulong, int> _nth = new Dictionary<ulong, int>(MaxDraws);
        private readonly HashSet<string> _flickering = new HashSet<string>(MaxEffects, StringComparer.Ordinal);
        private int _effectCount, _drawCount, _epoch;

        /// <summary>True on the capture where at least one new effect was classified as flickering.</summary>
        internal bool Changed { get; private set; }
        /// <summary>Number of effects currently classified as flickering lights in this room.</summary>
        internal int FlickeringCount => _flickering.Count;
        /// <summary>Vertices scanned during the last <see cref="Observe"/> call (drops to 0 once a room settles).</summary>
        internal int LastObservedVertices { get; private set; }

        internal void Reset()
        {
            for (int i = 0; i < _effectCount; i++) _effects[i].Id = null!;
            _effectCount = 0;
            _drawCount = 0;
            _epoch = 0;
            _effectMap.Clear();
            _drawMap.Clear();
            _nth.Clear();
            _flickering.Clear();
            Changed = false;
        }

        /// <summary>Whether <paramref name="id"/> has been classified as a flickering light in the current room.</summary>
        internal bool IsFlickering(string? id) => id != null && _flickering.Count > 0 && _flickering.Contains(id);

        /// <summary>Copies the currently classified effect ids into <paramref name="dest"/> (for census/diagnostics).</summary>
        internal void CopyFlickeringTo(List<string> dest)
        {
            dest.Clear();
            foreach (var id in _flickering) dest.Add(id);
        }

        /// <summary>
        /// Observes one newly decoded capture. Allocation-free after warm-up.
        /// Sets <see cref="Changed"/> to true if any effect newly became classified as a flickering light.
        /// </summary>
        internal void Observe(EffectDrawView.Frame capture, Func<int, string?> idOf, Func<int, bool>? placedByMatrix = null)
        {
            Changed = false;
            LastObservedVertices = 0;
            if (capture == null || capture.Draws.Count == 0) return;

            _epoch++;
            if (_epoch == int.MaxValue)
            {
                for (int i = 0; i < _accum.Length; i++) _accum[i].Epoch = 0;
                for (int i = 0; i < _drawCount; i++) _draws[i].LastEpoch = 0;
                _epoch = 1;
            }
            if ((_epoch & 63) == 0 && _drawCount > (MaxDraws * 3) / 4) PruneStaleDraws();
            _nth.Clear();

            int vertLimit = Math.Min(capture.Positions.Length, capture.Colours.Length);
            int drawCount = capture.Draws.Count;

            for (int i = 0; i < drawCount; i++)
            {
                var d = capture.Draws[i];
                int visible = d.VisibleVertices;
                if (d.Pass > EffectDrawView.PassDtt || d.LineList || visible < 3 || d.First < 0) continue;

                string? id = idOf(i);
                if (!AlwaysAtOne.IsFieldProgram(id)) continue;
                // Exclude effects attached to a character/object (0x0f) or placed by script display matrix (0x100):
                // save spheres, puzzle pedestals, actor-attached glows, and script-spawned story effects stay at game speed.
                if (placedByMatrix != null && placedByMatrix(i)) continue;

                int ei = GetOrAddEffect(id!);
                if (ei < 0) continue;

                // FrameBuffer (refraction / heat haze / distortion) and video draws cannot be rendered by AtOneDraw;
                // disqualify any field program that uses them so its refraction draws are never dropped at >1x.
                if (d.Texture == EffectDrawView.FrameBufferName || d.Texture == EffectDrawView.VideoTextureName)
                {
                    _effects[ei].HasFrameBuffer = true;
                    _effects[ei].Disqualified = true;
                    if (_effects[ei].Flickering)
                    {
                        _effects[ei].Flickering = false;
                        if (_flickering.Remove(_effects[ei].Id)) Changed = true;
                    }
                    continue;
                }

                if (_effects[ei].Flickering || _effects[ei].Disqualified) continue;

                var look = EffectDrawView.LookOf(d, capture.Blends);
                if (look.Mask == 0) continue;
                bool sub = look.Op == BlendOp.ReverseSubtract || look.Op == BlendOp.Subtract;
                bool add = !sub && ((d.Flags & 2) != 0 || (look.Dst == BlendMode.One && look.Op == BlendOp.Add));

                Vector3 sumP = Vector3.zero;
                Vector3 minP = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
                Vector3 maxP = new Vector3(float.MinValue, float.MinValue, float.MinValue);
                double drawLum = 0;
                int valid = 0;
                bool farCoord = false;
                int end = Math.Min(d.First + visible, vertLimit);
                int avail = end - d.First;
                if (avail < 3) continue;
                int stride = avail > MaxSampledVerts ? avail / MaxSampledVerts : 1;
                int sampled = 0;
                for (int v = d.First; v < end; v += stride)
                {
                    sampled++;
                    LastObservedVertices++;
                    var p = capture.Positions[v];
                    var c = capture.Colours[v];
                    if (!EffectDrawView.ValidPoint(p) || EffectDrawView.Unset(c)) continue;
                    if (Mathf.Abs(p.x) > MaxCoord || Mathf.Abs(p.y) > MaxCoord || Mathf.Abs(p.z) > MaxCoord)
                    {
                        farCoord = true;
                        break;
                    }
                    valid++;
                    sumP += p;
                    if (p.x < minP.x) minP.x = p.x; if (p.x > maxP.x) maxP.x = p.x;
                    if (p.y < minP.y) minP.y = p.y; if (p.y > maxP.y) maxP.y = p.y;
                    if (p.z < minP.z) minP.z = p.z; if (p.z > maxP.z) maxP.z = p.z;
                    if (!sub) drawLum += EmittedLum(in c, in look);
                }
                if (farCoord)
                {
                    _effects[ei].HasFarCoord = true;
                    _effects[ei].Disqualified = true;
                    continue;
                }
                if (valid < 3) continue;

                float spanX = maxP.x - minP.x;
                float spanY = maxP.y - minP.y;
                float spanZ = maxP.z - minP.z;
                float spanXZ = Mathf.Sqrt(spanX * spanX + spanZ * spanZ);
                float size = Mathf.Sqrt(spanXZ * spanXZ + spanY * spanY);
                bool flatHoriz = spanY < FlatWaterMaxY;
                bool flatWater = flatHoriz && spanXZ > FlatWaterMinXZ;
                double uvSum = 0;
                if (flatHoriz && spanXZ >= FlatRippleMinXZ && end <= capture.Uvs.Length)
                {
                    for (int v = d.First; v < end; v += stride)
                    {
                        var uv = capture.Uvs[v];
                        uvSum += uv.x + uv.y * 7.0;
                    }
                }
                Vector3 centroid = sumP / valid;
                double weight = sampled > 0 ? (double)avail / sampled : 1.0;
                int scaledVerts = Math.Max(valid, (int)Math.Round(valid * weight));

                // Accumulate per-effect frame stats.
                ref var acc = ref _accum[ei];
                if (acc.Epoch != _epoch)
                {
                    acc.Epoch = _epoch;
                    acc.Draws = 0; acc.AddDraws = 0; acc.NonAddDraws = 0; acc.FlatWaterDraws = 0; acc.FlatHorizDraws = 0;
                    acc.Verts = 0; acc.SumP = Vector3.zero;
                    acc.MinP = minP; acc.MaxP = maxP;
                    acc.Lum = 0;
                }
                else
                {
                    if (minP.x < acc.MinP.x) acc.MinP.x = minP.x; if (maxP.x > acc.MaxP.x) acc.MaxP.x = maxP.x;
                    if (minP.y < acc.MinP.y) acc.MinP.y = minP.y; if (maxP.y > acc.MaxP.y) acc.MaxP.y = maxP.y;
                    if (minP.z < acc.MinP.z) acc.MinP.z = minP.z; if (maxP.z > acc.MaxP.z) acc.MaxP.z = maxP.z;
                }
                acc.Draws++;
                if (add) acc.AddDraws++; else acc.NonAddDraws++;
                if (flatWater) acc.FlatWaterDraws++;
                if (flatHoriz) acc.FlatHorizDraws++;
                acc.Verts += scaledVerts;
                acc.SumP += sumP * (float)weight;
                acc.Lum += drawLum * weight;

                // Per-draw persistent tracking (Path 1): uses mean per-vertex luminance so particle-count jitter
                // cannot fake a brightness flicker.
                if (d.Key != 0)
                {
                    _nth.TryGetValue(d.Key, out int nth);
                    _nth[d.Key] = nth + 1;
                    int di = GetOrAddDraw(d.Key, nth, ei);
                    if (di >= 0) UpdateDraw(ref _draws[di], ref _effects[ei], add, flatWater, flatHoriz, visible, centroid, size, spanXZ, uvSum, drawLum / valid);
                }
            }

            // Finalize per-effect frame stats and check classification.
            for (int ei = 0; ei < _effectCount; ei++)
            {
                ref var acc = ref _accum[ei];
                if (acc.Epoch != _epoch || acc.Verts == 0) continue;
                ref var ef = ref _effects[ei];
                if (ef.Flickering || ef.Disqualified) continue;

                ef.Samples++;
                ef.AddDraws += acc.AddDraws;
                ef.NonAddDraws += acc.NonAddDraws;
                ef.FlatWaterDraws += acc.FlatWaterDraws;
                ef.FlatHorizDraws += acc.FlatHorizDraws;

                Vector3 c = acc.SumP / acc.Verts;
                float sx = acc.MaxP.x - acc.MinP.x, sy = acc.MaxP.y - acc.MinP.y, sz = acc.MaxP.z - acc.MinP.z;
                float size = Mathf.Sqrt(sx * sx + sy * sy + sz * sz);

                if (ef.Samples == 1)
                {
                    ef.FirstCentroid = ef.PrevCentroid = c;
                    ef.FirstSize = ef.MaxSize = size;
                    ef.LumMin = ef.LumMax = ef.AnchorLum = acc.Lum;
                }
                else
                {
                    if (size > ef.MaxSize) ef.MaxSize = size;
                    float drift = Vector3.Distance(c, ef.FirstCentroid);
                    float step = Vector3.Distance(c, ef.PrevCentroid);
                    if (drift > ef.MaxDrift) ef.MaxDrift = drift;
                    if (step > ef.MaxStep) ef.MaxStep = step;
                    ef.PrevCentroid = c;
                    if (acc.Lum < ef.LumMin) ef.LumMin = acc.Lum;
                    if (acc.Lum > ef.LumMax) ef.LumMax = acc.Lum;
                    UpdateTrend(acc.Lum, ef.LumMin, ef.LumMax, ef.LumSum / (ef.Samples - 1), ref ef.AnchorLum, ref ef.TrendDir, ref ef.Reversals);
                }
                ef.LumSum += acc.Lum;
                ef.LumSqSum += acc.Lum * acc.Lum;

                int totalDraws = ef.AddDraws + ef.NonAddDraws;
                if (ef.Samples >= MinSamples && totalDraws > 0 && ef.HasFlatRipple && ef.FlatHorizDraws > totalDraws / 2)
                {
                    ef.Disqualified = true;
                    continue;
                }
                if (ef.Samples >= DisqualifySamples && totalDraws > 0 && (ef.AddDraws == 0 || ef.FlatWaterDraws == totalDraws))
                {
                    ef.Disqualified = true;
                    continue;
                }

                if (QualifiesEffect(in ef))
                {
                    ef.Flickering = true;
                    if (_flickering.Add(ef.Id)) Changed = true;
                }
                else if (ef.Samples >= SettleDisqualifySamples)
                {
                    ef.Disqualified = true;
                }
            }
        }

        private void UpdateDraw(ref DrawSlot ds, ref EffectSlot ef, bool add, bool flatWater, bool flatHoriz, int verts,
            Vector3 centroid, float size, float spanXZ, double uvSum, double meanVertLum)
        {
            ds.LastEpoch = _epoch;
            ds.Samples++;
            if (add) ds.AddCount++; else ds.NonAddCount++;
            if (flatWater) ds.FlatWaterCount++;
            if (flatHoriz) ds.FlatHorizCount++;

            if (ds.Samples == 1)
            {
                ds.FirstVerts = verts;
                ds.FirstCentroid = ds.PrevCentroid = centroid;
                ds.FirstSize = ds.MinSize = ds.MaxSize = size;
                ds.MaxSpanXZ = spanXZ;
                ds.LumMin = ds.LumMax = ds.AnchorLum = meanVertLum;
                if (flatHoriz && spanXZ >= FlatRippleMinXZ) { ds.FirstUvSum = uvSum; ds.HasFirstUv = true; }
            }
            else
            {
                if (size < ds.MinSize) ds.MinSize = size;
                if (size > ds.MaxSize) ds.MaxSize = size;
                if (spanXZ > ds.MaxSpanXZ) ds.MaxSpanXZ = spanXZ;
                if (flatHoriz && spanXZ >= FlatRippleMinXZ)
                {
                    if (!ds.HasFirstUv) { ds.FirstUvSum = uvSum; ds.HasFirstUv = true; }
                    else if (Math.Abs(uvSum - ds.FirstUvSum) > 1e-3) ds.UvChanged = true;
                }
                int vDelta = Math.Abs(verts - ds.FirstVerts);
                if (vDelta > ds.MaxVertDelta) ds.MaxVertDelta = vDelta;
                float drift = Vector3.Distance(centroid, ds.FirstCentroid);
                float step = Vector3.Distance(centroid, ds.PrevCentroid);
                float sizeDrift = Mathf.Abs(size - ds.FirstSize);
                if (drift > ds.MaxDrift) ds.MaxDrift = drift;
                if (step > ds.MaxStep) ds.MaxStep = step;
                if (sizeDrift > ds.MaxSizeDrift) ds.MaxSizeDrift = sizeDrift;
                ds.PrevCentroid = centroid;
                if (meanVertLum < ds.LumMin) ds.LumMin = meanVertLum;
                if (meanVertLum > ds.LumMax) ds.LumMax = meanVertLum;
                UpdateTrend(meanVertLum, ds.LumMin, ds.LumMax, ds.LumSum / (ds.Samples - 1), ref ds.AnchorLum, ref ds.TrendDir, ref ds.Reversals);
            }
            ds.LumSum += meanVertLum;
            ds.LumSqSum += meanVertLum * meanVertLum;

            if (!ds.Qualified && ds.Samples >= MinSamples && ds.AddCount > ds.NonAddCount
                && ds.FlatWaterCount == 0 && ds.MinSize >= MinDrawSize && ds.MaxSize <= MaxDrawSize)
            {
                // Flat horizontal planes with scrolling UVs or moving/expanding vertices are water ripples (e.g. ptkl10 dock rings),
                // whereas completely stationary static-UV horizontal light pools (e.g. bsvr03 table lantern pools) still qualify.
                bool flatRipple = ds.FlatHorizCount > ds.Samples / 2 && ds.MaxSpanXZ >= FlatRippleMinXZ
                    && (ds.UvChanged || ds.MaxDrift > 0.1f || ds.MaxSizeDrift > 0.2f);
                if (flatRipple) { ef.HasFlatRipple = true; return; }

                int vertLimit = Math.Max(2, ds.FirstVerts / 20);
                float sizeLimit = Mathf.Min(MaxDrawSizeDriftCap, Mathf.Max(MaxDrawSizeDriftBase, ds.FirstSize * MaxDrawSizeDriftRatio));
                if (ds.MaxVertDelta <= vertLimit && ds.MaxStep <= MaxDrawStep && ds.MaxDrift <= MaxDrawDrift && ds.MaxSizeDrift <= sizeLimit)
                {
                    double mean = ds.LumSum / ds.Samples;
                    if (mean >= MinMeanLum && ds.Reversals >= MinReversals && (ds.LumMax - ds.LumMin) >= mean * MinPeakSwingRatio)
                    {
                        double variance = Math.Max(0.0, ds.LumSqSum / ds.Samples - mean * mean);
                        double cv = Math.Sqrt(variance) / mean;
                        if (cv >= MinCv)
                        {
                            ds.Qualified = true;
                            ef.HasQualifiedDraw = true;
                        }
                    }
                }
            }
        }

        private static bool QualifiesEffect(in EffectSlot ef)
        {
            if (ef.HasFrameBuffer || ef.HasFarCoord || ef.Disqualified || ef.Samples < MinSamples) return false;
            int totalDraws = ef.AddDraws + ef.NonAddDraws;
            if (totalDraws == 0) return false;
            double addShare = (double)ef.AddDraws / totalDraws;
            double flatWaterShare = (double)ef.FlatWaterDraws / totalDraws;
            if (addShare < 0.50 || flatWaterShare > 0.50) return false;

            double mean = ef.LumSum / ef.Samples;
            double effCv = mean >= MinMeanLum ? Math.Sqrt(Math.Max(0.0, ef.LumSqSum / ef.Samples - mean * mean)) / mean : 0.0;

            // Require visible combined brightness variation across the whole effect: rejects steady multi-draw
            // objects (Save Spheres, steady lanterns/orbs with one faint sub-draw, far-plane clutter) whose
            // overall brightness barely moves (effCv < 0.035).
            if (effCv < MinEffCv) return false;

            // Path 1: effect owns at least one persistent stationary additive light draw whose brightness loops.
            if (ef.HasQualifiedDraw) return true;

            // Path 2: compact stationary additive emitter (e.g., multi-particle temple candle/brazier) whose combined brightness loops.
            if (!ef.HasFlatRipple && addShare >= 0.75 && ef.FlatWaterDraws == 0 && ef.MaxSize >= MinDrawSize && ef.MaxSize <= MaxCompactEmitterSize)
            {
                float driftLimit = Mathf.Min(MaxCompactEmitterDriftCap, Mathf.Max(0.5f, ef.MaxSize * 0.10f));
                if (ef.MaxStep <= MaxCompactEmitterStep && ef.MaxDrift <= driftLimit
                    && ef.Reversals >= MinReversals && effCv >= MinCv
                    && (ef.LumMax - ef.LumMin) >= mean * MinPeakSwingRatio)
                    return true;
            }
            return false;
        }

        /// <summary>
        /// Hysteresis trend tracker: <paramref name="anchor"/> tracks the running extremum in the current direction,
        /// and a reversal only counts when <paramref name="lum"/> pulls back from that extremum by at least
        /// <c>max(15% of span, 5% of mean)</c>. Prevents 1-LSB quantization jitter or monotonic fade-in settling from
        /// fabricating reversals.
        /// </summary>
        private static void UpdateTrend(double lum, double min, double max, double mean, ref double anchor, ref int dir, ref int reversals)
        {
            double span = max - min;
            double deadband = Math.Max(span * 0.15, mean * 0.05);
            if (deadband < 1e-4) deadband = 1e-4;
            if (dir == 0)
            {
                double diff = lum - anchor;
                if (Math.Abs(diff) >= deadband)
                {
                    dir = diff > 0 ? 1 : -1;
                    anchor = lum;
                }
                return;
            }
            if (dir > 0)
            {
                if (lum > anchor) { anchor = lum; return; }
                if (anchor - lum >= deadband) { dir = -1; reversals++; anchor = lum; }
            }
            else
            {
                if (lum < anchor) { anchor = lum; return; }
                if (lum - anchor >= deadband) { dir = 1; reversals++; anchor = lum; }
            }
        }

        private int GetOrAddEffect(string id)
        {
            if (_effectMap.TryGetValue(id, out int idx)) return idx;
            if (_effectCount >= MaxEffects) return -1;
            idx = _effectCount++;
            _effects[idx] = new EffectSlot { Id = id };
            _accum[idx].Epoch = 0;
            _effectMap[id] = idx;
            return idx;
        }

        private int GetOrAddDraw(ulong key, int nth, int effectIndex)
        {
            var k = (key, nth);
            if (_drawMap.TryGetValue(k, out int idx)) return idx;
            if (_drawCount >= MaxDraws) return -1;
            idx = _drawCount++;
            _draws[idx] = new DrawSlot { Key = key, Nth = nth, EffectIndex = effectIndex, LastEpoch = _epoch };
            _drawMap[k] = idx;
            return idx;
        }

        /// <summary>Evicts dead transient particle draws absent for &gt; <see cref="StaleDrawAge"/> captures without allocating.</summary>
        private void PruneStaleDraws()
        {
            int i = 0;
            while (i < _drawCount)
            {
                ref var ds = ref _draws[i];
                bool dead = !ds.Qualified && (_epoch - ds.LastEpoch > StaleDrawAge || _effects[ds.EffectIndex].Flickering || _effects[ds.EffectIndex].Disqualified);
                if (!dead) { i++; continue; }
                _drawMap.Remove((ds.Key, ds.Nth));
                int last = --_drawCount;
                if (i < last)
                {
                    _draws[i] = _draws[last];
                    _drawMap[(_draws[i].Key, _draws[i].Nth)] = i;
                }
            }
        }

        /// <summary>Vertex emitted luminance matching ClassicEffect.shader's PS2 2x colour and _Form.</summary>
        private static double EmittedLum(in Color c, in EffectDrawView.Look look)
        {
            float r2 = c.r * 2f; if (r2 < 0f) r2 = 0f; else if (r2 > 1f) r2 = 1f;
            float g2 = c.g * 2f; if (g2 < 0f) g2 = 0f; else if (g2 > 1f) g2 = 1f;
            float b2 = c.b * 2f; if (b2 < 0f) b2 = 0f; else if (b2 > 1f) b2 = 1f;
            float a2 = c.a * 2f; if (a2 < 0f) a2 = 0f; else if (a2 > 1f) a2 = 1f;
            float er, eg, eb;
            if (look.Form == 1) { er = r2 * a2; eg = g2 * a2; eb = b2 * a2; }
            else if (look.Form == 2 || look.Form == 3)
            {
                er = 2f * c.a * c.r; if (er < 0f) er = 0f; else if (er > 1f) er = 1f;
                eg = 2f * c.a * c.g; if (eg < 0f) eg = 0f; else if (eg > 1f) eg = 1f;
                eb = 2f * c.a * c.b; if (eb < 0f) eb = 0f; else if (eb > 1f) eb = 1f;
            }
            else
            {
                float mul = look.Src == BlendMode.SrcAlpha ? a2 : 1f;
                er = r2 * mul; eg = g2 * mul; eb = b2 * mul;
            }
            return 0.2126 * er + 0.7152 * eg + 0.0722 * eb;
        }
    }
}
