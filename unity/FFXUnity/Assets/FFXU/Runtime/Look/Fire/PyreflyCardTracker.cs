// FFXU (lane intro-pyreflies): zero-GC extraction and frame-to-frame matching of the opening scene's
// native pyrefly effect cards (znkd06-fp5, znkd06-fp6, znkd06-fp17) from EffectDrawView.Frame.
// Lane B197 (field-pyreflies): the same tracker for every field room's pyrefly cards: its programs and texture
// kinds come from the caller (FieldPyreflies), it can refuse new cards when full instead of evicting old ones, and
// it remembers which draws belong to a tracked card (DrawTracked) so only those draws are hidden.
#nullable enable
using System;
using FFXU.Runtime.Effects;
using FFXU.Runtime.Effects.Remaster;
using UnityEngine;

namespace FFXU.Runtime.Looks.Fire
{
    internal sealed class PyreflyCardTracker
    {
        internal const int MaxObserved = 64;
        internal const int MaxTracked = 64;
        internal const int MaxSeedTrailPoints = 16;

        private const int MaxScratchTrail = 64;
        private const float MinAlpha = 0.002f;
        private const float MinArea2 = 1e-6f;
        private const float BaseNnGate = 2.0f;
        private const float MaxNnGate = 12.0f;
        private const float BaseHi32WarpGate = 5.0f;
        private const float MaxHi32WarpGate = 15.0f;
        private const int RetireMissingUpdates = 2;
        /// <summary>
        /// Lane B249: a keyed group whose head quads' centres spread further than this many of its smallest head quad's
        /// widths is not one fly. ikai06's fp10 key 00D1E068 draws six or seven glints over Chappu's body (and one big
        /// glow, 8.9 units wide) under one key with no trail: averaged into one fly, its centre jumped 0.3-1.2 units per
        /// update where a real fly moves about 0.1 ("a pyrefly freaking out inside him"). Such a group is left to the
        /// game's own cards. One fly's head quads share a centre.
        /// </summary>
        internal const float MaxHeadSpreadInWidths = 2f;
        /// <summary>Lane B249: the smallest width <see cref="MaxHeadSpreadInWidths"/> counts in (world units), so tiny
        /// sparkle quads never make a fly's own heads look scattered.</summary>
        internal const float MinScatterWidth = 0.75f;

        internal enum DrawKind
        {
            Other = 0,
            Head = 1,
            Trail = 2,
            HeroFlare = 3,
            Generic = 4,
        }

        internal struct ObservedCard
        {
            public int ProgIdx;
            public uint Hi32;
            public Vector3 HeadPos;
            public float Alpha;
            public float HeadWidth;
            public bool HasHeroFlare;
            public bool HasTrailRgb;
            public Color TrailRgb;
            public int TrailQuadCount;
            public int SeedOffset;
            public int SeedCount;
        }

        internal struct TrackedFly
        {
            public bool Active;
            public int ProgIdx;
            public uint Hi32;
            public uint StableId;
            public uint Seed;
            public Vector3 PrevPos;
            public Vector3 CurPos;
            public Vector3 Velocity;
            public float PrevAlpha;
            public float CurAlpha;
            public float HeadWidth;
            public float Hue;
            public float Age;
            public bool HasPrev;
            public bool HasHeroFlare;
            public bool JustSpawned;
            public int SpawnObservedIdx;
            public int MissingUpdates;
            public uint LastSeenUpdate;
            public PyreSmoke.PlacedFlyHandle Handle;
            public Vector3 LastRenderPos;
            public float LastRenderAlpha;
        }

        internal readonly struct TrackedSnapshot
        {
            public readonly Vector3 FlyPos;
            public readonly float FlyAlpha;
            public readonly Vector3 CardPos;
            /// <summary>The card's place one update before (the fly moves from there to <see cref="CardPos"/>).</summary>
            public readonly Vector3 CardPrevPos;
            public readonly float CardAlpha;
            public readonly int ProgIdx;
            public readonly uint Hi32;
            public readonly int MissingUpdates;

            public TrackedSnapshot(Vector3 flyPos, float flyAlpha, Vector3 cardPos, float cardAlpha, int progIdx, uint hi32, int missingUpdates)
                : this(flyPos, flyAlpha, cardPos, cardPos, cardAlpha, progIdx, hi32, missingUpdates) { }

            public TrackedSnapshot(Vector3 flyPos, float flyAlpha, Vector3 cardPos, Vector3 cardPrevPos, float cardAlpha, int progIdx,
                uint hi32, int missingUpdates)
            {
                FlyPos = flyPos;
                FlyAlpha = flyAlpha;
                CardPos = cardPos;
                CardPrevPos = cardPrevPos;
                CardAlpha = cardAlpha;
                ProgIdx = progIdx;
                Hi32 = hi32;
                MissingUpdates = missingUpdates;
            }
        }

        private struct GroupAccum
        {
            public int ProgIdx;
            public uint Hi32;
            public Vector3 HeadSum;
            public Vector3 HeadMin, HeadMax;
            public int HeadQuadCount;
            public float HeadWidthMax;
            public float HeadWidthMin;
            public float HeadAlphaSum;
            public bool HasHeroFlare;
            public bool HasTrailRgb;
            public Color TrailRgb;
            public int TrailQuadCount;
            public bool HasFallbackHead;
            public Vector3 FallbackHeadPos;
            public float FallbackAlpha;
            public float FallbackWidth;
            public int SeedOffset;
            public int SeedCount;
        }

        private readonly int _maxObserved, _maxTracked;
        private readonly bool _evictWhenFull, _allowUnkeyed;
        private readonly Func<string?, int> _programOf;
        private readonly Func<string?, string?, DrawKind> _kindOf;
        private readonly Func<string?, bool>? _mayMatchTexture;
        private readonly uint _seedSalt;
        private readonly GroupAccum[] _groups;
        private readonly ObservedCard[] _observed;
        private readonly Vector3[] _observedSeedPts;
        private readonly Vector3[] _scratchTrail = new Vector3[MaxScratchTrail];
        private readonly TrackedFly[] _tracked;
        private readonly bool[] _obsMatched;
        private readonly bool[] _trkMatched;
        private readonly int[] _unmatchedTrk;
        private readonly int[] _unmatchedObs;
        private readonly PyreSmoke.PlacedFlyHandle[] _retiredHandles;
        // lane B197: which draws made which card. A keyed draw's group (-1: none), each group's observed card (-1: none),
        // each observed card's tracked slot (-1: none, the tracker was full); an unkeyed draw's own observed cards.
        private int[] _drawGroup = new int[256];
        private int[] _drawObsFirst = new int[256];
        private int[] _drawObsCount = new int[256];
        private int _drawCount;
        private readonly int[] _groupObs;
        private readonly int[] _obsSlot;
        private int _refused;

        /// <summary>
        /// B79's tracker: the opening's three programs (<see cref="IndexOfProgram"/>), B79's texture kinds, evicting the
        /// oldest fly when a new card comes and all <see cref="MaxTracked"/> slots are taken.
        /// </summary>
        internal PyreflyCardTracker() : this(MaxTracked, MaxObserved, true, IndexOfProgram, (_, tex) => ClassifyTexture(tex), 0x15Du, allowUnkeyed: true) { }

        /// <summary>
        /// Lane B197: a tracker of <paramref name="capacity"/> flies over <paramref name="maxObserved"/> cards a
        /// capture. <paramref name="programOf"/> gives a draw's program index (-1: not a pyrefly program);
        /// <paramref name="kindOf"/> (effect id, texture) its kind. Without <paramref name="evictWhenFull"/> a card
        /// that finds every slot taken is left untracked (<see cref="DrawTracked"/> false: the game draws it).
        /// </summary>
        internal PyreflyCardTracker(int capacity, int maxObserved, bool evictWhenFull,
            Func<string?, int> programOf, Func<string?, string?, DrawKind> kindOf, uint seedSalt,
            bool allowUnkeyed = true, Func<string?, bool>? mayMatchTexture = null)
        {
            _maxTracked = Math.Max(1, capacity);
            _maxObserved = Math.Max(1, maxObserved);
            _evictWhenFull = evictWhenFull;
            _allowUnkeyed = allowUnkeyed;
            _programOf = programOf;
            _kindOf = kindOf;
            _mayMatchTexture = mayMatchTexture;
            _seedSalt = seedSalt;
            _groups = new GroupAccum[_maxObserved];
            _observed = new ObservedCard[_maxObserved];
            _observedSeedPts = new Vector3[_maxObserved * MaxSeedTrailPoints];
            _tracked = new TrackedFly[_maxTracked];
            _obsMatched = new bool[_maxObserved];
            _trkMatched = new bool[_maxTracked];
            _unmatchedTrk = new int[_maxTracked];
            _unmatchedObs = new int[_maxObserved];
            _retiredHandles = new PyreSmoke.PlacedFlyHandle[_maxTracked];
            _groupObs = new int[_maxObserved];
            _obsSlot = new int[_maxObserved];
        }

        /// <summary>The fly slots (<see cref="Slot"/> takes 0 to Capacity - 1).</summary>
        internal int Capacity => _maxTracked;
        /// <summary>Lane B197: cards of the last capture left to the game because every slot was taken.</summary>
        internal int Refused => _refused;

        private int _observedCount;
        private int _activeCount;
        private int _retiredCount;
        private uint _nextStableId;
        private uint _lastUpdate;
        private bool _hasLastUpdate;

        internal int ObservedCount => _observedCount;
        internal int ActiveCount => _activeCount;
        internal int RetiredCount => _retiredCount;
        internal Vector3[] SeedBuffer => _observedSeedPts;

        internal ref readonly ObservedCard Observed(int index) => ref _observed[index];
        internal ref TrackedFly Slot(int index) => ref _tracked[index];
        internal PyreSmoke.PlacedFlyHandle RetiredHandle(int index) => _retiredHandles[index];

        internal void Clear()
        {
            _drawCount = 0;
            for (int i = 0; i < _maxTracked; i++)
            {
                _tracked[i].Active = false;
                _tracked[i].Handle = default;
            }
            _activeCount = 0;
            _observedCount = 0;
            _retiredCount = 0;
            _refused = 0;
            _hasLastUpdate = false;
        }

        internal static int IndexOfProgram(string? id)
        {
            if (id == null) return -1;
            var keys = OpeningPyreflies.Keys;
            for (int i = 0; i < keys.Length; i++)
                if (string.Equals(keys[i], id, StringComparison.Ordinal)) return i;
            return -1;
        }

        internal static DrawKind ClassifyTexture(string? tex)
        {
            if (string.IsNullOrEmpty(tex)) return DrawKind.Generic;
            if (tex.IndexOf("14496_", StringComparison.Ordinal) >= 0) return DrawKind.Head;
            if (tex.IndexOf("14592_", StringComparison.Ordinal) >= 0) return DrawKind.Trail;
            if (tex.IndexOf("14272_", StringComparison.Ordinal) >= 0 || tex.IndexOf("14304_", StringComparison.Ordinal) >= 0) return DrawKind.HeroFlare;
            return DrawKind.Other;
        }

        internal int Extract(EffectDrawView.Frame frame, Func<int, string?> idOf)
        {
            _observedCount = 0;
            int groupCount = 0;
            int drawCount = frame.Draws.Count;
            if (_drawGroup.Length < drawCount)
            {
                int n = Math.Max(drawCount, _drawGroup.Length * 2);
                _drawGroup = new int[n]; _drawObsFirst = new int[n]; _drawObsCount = new int[n];
            }
            _drawCount = drawCount;
            for (int i = 0; i < drawCount; i++) { _drawGroup[i] = -1; _drawObsCount[i] = 0; }

            for (int i = 0; i < drawCount; i++)
            {
                var d = frame.Draws[i];
                if (d.Pass > EffectDrawView.PassDtt || d.Vertices <= 0 || d.IndexCount < 6 || d.LineList) continue;
                if (_mayMatchTexture != null && !_mayMatchTexture(d.Texture)) continue;
                string? id = idOf(i);
                int progIdx = _programOf(id);
                if (progIdx < 0) continue;

                var kind = _kindOf(id, d.Texture);
                if (kind == DrawKind.Other) continue;

                uint hi32 = (uint)(d.Key >> 32);
                int quadCount = d.IndexCount / 6;

                if (d.Key != 0 && hi32 != 0)
                {
                    int gIdx = FindOrAddGroup(ref groupCount, progIdx, hi32);
                    if (gIdx < 0) continue;
                    _drawGroup[i] = gIdx;
                    ref var g = ref _groups[gIdx];

                    if (kind == DrawKind.Head || kind == DrawKind.Generic)
                    {
                        for (int q = 0; q < quadCount; q++)
                        {
                            if (!TryExtractQuad(frame, in d, d.IndexFirst + q * 6, requireAlpha: true, out var center, out float width, out var col))
                                continue;
                            g.HeadSum += center;
                            if (g.HeadQuadCount == 0) { g.HeadMin = center; g.HeadMax = center; g.HeadWidthMin = width; }
                            else
                            {
                                g.HeadMin = Vector3.Min(g.HeadMin, center); g.HeadMax = Vector3.Max(g.HeadMax, center);
                                if (width < g.HeadWidthMin) g.HeadWidthMin = width;
                            }
                            g.HeadQuadCount++;
                            if (width > g.HeadWidthMax) g.HeadWidthMax = width;
                            g.HeadAlphaSum += Mathf.Clamp01(col.a);
                        }
                    }
                    else if (kind == DrawKind.Trail)
                    {
                        int scratchCount = 0;
                        int validQuads = 0;
                        for (int q = 0; q < quadCount; q++)
                        {
                            if (!TryExtractQuad(frame, in d, d.IndexFirst + q * 6, requireAlpha: false, out var center, out float width, out var col))
                                continue;
                            if (validQuads == 0 && !g.HasTrailRgb && (col.r + col.g + col.b) > 0.02f)
                            {
                                g.HasTrailRgb = true;
                                g.TrailRgb = col;
                            }
                            if (!g.HasFallbackHead && col.a > MinAlpha)
                            {
                                g.HasFallbackHead = true;
                                g.FallbackHeadPos = center;
                                g.FallbackAlpha = Mathf.Clamp01(col.a);
                                g.FallbackWidth = width;
                            }
                            if (scratchCount < MaxScratchTrail) _scratchTrail[scratchCount++] = center;
                            validQuads++;
                        }
                        g.TrailQuadCount += validQuads;
                        if (scratchCount >= 2 && g.SeedCount == 0)
                        {
                            int take = Math.Min(scratchCount, MaxSeedTrailPoints);
                            int dstBase = g.SeedOffset;
                            if (scratchCount <= MaxSeedTrailPoints)
                            {
                                for (int s = 0; s < take; s++) _observedSeedPts[dstBase + s] = _scratchTrail[s];
                            }
                            else
                            {
                                for (int s = 0; s < take; s++)
                                {
                                    int src = (int)Math.Round(s * (double)(scratchCount - 1) / (take - 1));
                                    _observedSeedPts[dstBase + s] = _scratchTrail[src];
                                }
                            }
                            g.SeedCount = take;
                        }
                    }
                    else if (kind == DrawKind.HeroFlare)
                    {
                        for (int q = 0; q < quadCount; q++)
                        {
                            if (TryExtractQuad(frame, in d, d.IndexFirst + q * 6, requireAlpha: false, out _, out _, out _))
                            {
                                g.HasHeroFlare = true;
                                break;
                            }
                        }
                    }
                }
                else if (_allowUnkeyed)
                {
                    // Unkeyed / synthetic quads (d.Key == 0): emit each valid quad directly as an ObservedCard.
                    if (kind == DrawKind.HeroFlare) continue;
                    _drawObsFirst[i] = _observedCount;
                    bool truncated = false;
                    for (int q = 0; q < quadCount; q++)
                    {
                        if (!TryExtractQuad(frame, in d, d.IndexFirst + q * 6, requireAlpha: true, out var center, out float width, out var col))
                            continue;
                        if (_observedCount >= _maxObserved) { truncated = true; break; }
                        _observed[_observedCount++] = new ObservedCard
                        {
                            ProgIdx = progIdx,
                            Hi32 = 0,
                            HeadPos = center,
                            Alpha = Mathf.Clamp01(col.a),
                            HeadWidth = width > 0.05f ? width : DefaultHeadWidth(progIdx),
                            HasHeroFlare = false,
                            HasTrailRgb = (col.r + col.g + col.b) > 0.02f,
                            TrailRgb = col,
                            TrailQuadCount = 0,
                            SeedOffset = 0,
                            SeedCount = 0,
                        };
                    }
                    // If _maxObserved cut the draw short, never hide the whole draw with untracked quads left behind.
                    _drawObsCount[i] = truncated ? -1 : _observedCount - _drawObsFirst[i];
                }
            }

            // Finalize keyed draw groups into _observed (ignoring dead-tail 14592 draws with 0 valid quads).
            for (int gIdx = 0; gIdx < groupCount; gIdx++) _groupObs[gIdx] = -1;
            for (int gIdx = 0; gIdx < groupCount && _observedCount < _maxObserved; gIdx++)
            {
                ref readonly var g = ref _groups[gIdx];
                // lane B249: scattered heads under one key are many glints, not a fly: the game draws them
                if (g.HeadQuadCount > 1 && ScatteredHeads(g.HeadMax - g.HeadMin, g.HeadWidthMin))
                {
                    ScatteredGroups++;
                    continue;
                }
                if (g.HeadQuadCount > 0 || (g.HasFallbackHead && g.TrailQuadCount > 0)) _groupObs[gIdx] = _observedCount;
                if (g.HeadQuadCount > 0)
                {
                    float inv = 1f / g.HeadQuadCount;
                    _observed[_observedCount++] = new ObservedCard
                    {
                        ProgIdx = g.ProgIdx,
                        Hi32 = g.Hi32,
                        HeadPos = g.HeadSum * inv,
                        Alpha = Mathf.Clamp01(g.HeadAlphaSum * inv),
                        HeadWidth = g.HeadWidthMax > 0.05f ? g.HeadWidthMax : DefaultHeadWidth(g.ProgIdx),
                        HasHeroFlare = g.HasHeroFlare,
                        HasTrailRgb = g.HasTrailRgb,
                        TrailRgb = g.TrailRgb,
                        TrailQuadCount = g.TrailQuadCount,
                        SeedOffset = g.SeedOffset,
                        SeedCount = g.SeedCount,
                    };
                }
                else if (g.HasFallbackHead && g.TrailQuadCount > 0)
                {
                    _observed[_observedCount++] = new ObservedCard
                    {
                        ProgIdx = g.ProgIdx,
                        Hi32 = g.Hi32,
                        HeadPos = g.FallbackHeadPos,
                        Alpha = g.FallbackAlpha,
                        HeadWidth = g.FallbackWidth > 0.05f ? g.FallbackWidth : DefaultHeadWidth(g.ProgIdx),
                        HasHeroFlare = g.HasHeroFlare,
                        HasTrailRgb = g.HasTrailRgb,
                        TrailRgb = g.TrailRgb,
                        TrailQuadCount = g.TrailQuadCount,
                        SeedOffset = g.SeedOffset,
                        SeedCount = g.SeedCount,
                    };
                }
            }

            return _observedCount;
        }

        internal void Ingest(EffectDrawView.Frame frame, Func<int, string?> idOf, uint captureUpdate, bool cut)
        {
            _retiredCount = 0;

            if (_hasLastUpdate)
            {
                if (captureUpdate < _lastUpdate || captureUpdate - _lastUpdate > 30u)
                    cut = true;
            }
            _lastUpdate = captureUpdate;
            _hasLastUpdate = true;

            if (cut)
            {
                for (int i = 0; i < _maxTracked; i++)
                {
                    if (!_tracked[i].Active) continue;
                    if (_tracked[i].Handle.IsValid && _retiredCount < _retiredHandles.Length)
                        _retiredHandles[_retiredCount++] = _tracked[i].Handle;
                    _tracked[i].Active = false;
                    _tracked[i].Handle = default;
                }
                _activeCount = 0;
            }

            int obsCount = Extract(frame, idOf);
            _refused = 0;

            for (int i = 0; i < obsCount; i++) { _obsMatched[i] = false; _obsSlot[i] = -1; }
            for (int i = 0; i < _maxTracked; i++)
            {
                _trkMatched[i] = false;
                if (_tracked[i].Active)
                {
                    _tracked[i].JustSpawned = false;
                    _tracked[i].SpawnObservedIdx = -1;
                }
            }

            if (!cut && _activeCount > 0 && obsCount > 0)
            {
                // Pass 1: exact (ProgIdx, Hi32) match for keyed instances with warp guard.
                // Match currently-live slots (MissingUpdates == 0) before grace slots so a dying grace slot
                // whose doubled gap widened its warp gate cannot hijack a reused Hi32 from a newly spawned fly.
                for (int gracePass = 0; gracePass < 2; gracePass++)
                {
                    for (int ti = 0; ti < _maxTracked; ti++)
                    {
                        ref var t = ref _tracked[ti];
                        if (!t.Active || _trkMatched[ti] || t.Hi32 == 0) continue;
                        bool isGrace = t.MissingUpdates > 0;
                        if ((gracePass == 0) == isGrace) continue;
                        uint gap = ComputeGap(t.LastSeenUpdate, captureUpdate);
                        float warpGate = Mathf.Min(MaxHi32WarpGate, BaseHi32WarpGate * gap);
                        float warpGateSq = warpGate * warpGate;
                        for (int oi = 0; oi < obsCount; oi++)
                        {
                            if (_obsMatched[oi]) continue;
                            ref readonly var o = ref _observed[oi];
                            if (o.ProgIdx != t.ProgIdx || o.Hi32 != t.Hi32) continue;
                            if ((o.HeadPos - t.CurPos).sqrMagnitude <= warpGateSq)
                            {
                                ApplyMatch(ref t, in o, captureUpdate);
                                _trkMatched[ti] = true;
                                _obsMatched[oi] = true;
                                _obsSlot[oi] = ti;
                            }
                            break;
                        }
                    }
                }

                // Pass 2: velocity-predicted globally-closest nearest-centre within same ProgIdx,
                // over compact unmatched lists (0 work when Pass 1 matched every live fly).
                int uTrk = 0;
                for (int ti = 0; ti < _maxTracked; ti++)
                    if (_tracked[ti].Active && !_trkMatched[ti]) _unmatchedTrk[uTrk++] = ti;
                int uObs = 0;
                if (uTrk > 0)
                    for (int oi = 0; oi < obsCount; oi++)
                        if (!_obsMatched[oi]) _unmatchedObs[uObs++] = oi;
                while (uTrk > 0 && uObs > 0)
                {
                    int bestUi = -1;
                    int bestUj = -1;
                    float bestDistSq = float.MaxValue;
                    for (int ui = 0; ui < uTrk; ui++)
                    {
                        int ti = _unmatchedTrk[ui];
                        ref readonly var t = ref _tracked[ti];
                        uint gap = ComputeGap(t.LastSeenUpdate, captureUpdate);
                        Vector3 pred = t.HasPrev ? t.CurPos + t.Velocity * gap : t.CurPos;
                        float nnGate = Mathf.Min(MaxNnGate, BaseNnGate * gap);
                        float nnGateSq = nnGate * nnGate;
                        float rawGate = Mathf.Min(MaxHi32WarpGate, 3.0f * gap);
                        float rawGateSq = rawGate * rawGate;
                        for (int uj = 0; uj < uObs; uj++)
                        {
                            int oi = _unmatchedObs[uj];
                            ref readonly var o = ref _observed[oi];
                            if (o.ProgIdx != t.ProgIdx) continue;
                            float d2 = (o.HeadPos - pred).sqrMagnitude;
                            if (d2 > nnGateSq || d2 >= bestDistSq) continue;
                            if ((o.HeadPos - t.CurPos).sqrMagnitude > rawGateSq) continue;
                            bestDistSq = d2;
                            bestUi = ui;
                            bestUj = uj;
                        }
                    }
                    if (bestUi < 0) break;
                    int bestTi = _unmatchedTrk[bestUi];
                    int bestOi = _unmatchedObs[bestUj];
                    ApplyMatch(ref _tracked[bestTi], in _observed[bestOi], captureUpdate);
                    _trkMatched[bestTi] = true;
                    _obsMatched[bestOi] = true;
                    _obsSlot[bestOi] = bestTi;
                    _unmatchedTrk[bestUi] = _unmatchedTrk[--uTrk];
                    _unmatchedObs[bestUj] = _unmatchedObs[--uObs];
                }
            }

            // Advance unmatched tracked flies; retire after RetireMissingUpdates consecutive missed captures.
            for (int ti = 0; ti < _maxTracked; ti++)
            {
                ref var t = ref _tracked[ti];
                if (!t.Active || _trkMatched[ti]) continue;
                t.MissingUpdates++;
                if (t.MissingUpdates >= RetireMissingUpdates)
                {
                    if (t.Handle.IsValid && _retiredCount < _retiredHandles.Length)
                        _retiredHandles[_retiredCount++] = t.Handle;
                    t.Active = false;
                    t.Handle = default;
                    _activeCount--;
                }
                else
                {
                    t.PrevPos = t.CurPos;
                    t.PrevAlpha = t.CurAlpha;
                    t.CurAlpha *= 0.5f;
                }
            }

            // Spawn new tracked flies for unmatched observed cards.
            for (int oi = 0; oi < obsCount; oi++)
            {
                if (_obsMatched[oi]) continue;
                int slot = AllocateTrackedSlot();
                if (slot < 0) { _refused++; continue; }
                _obsSlot[oi] = slot;
                ref var t = ref _tracked[slot];
                ref readonly var o = ref _observed[oi];

                uint stableId = ++_nextStableId;
                uint seed = ComputeSeed(o.ProgIdx, o.Hi32, stableId, _seedSalt);
                t.Active = true;
                t.ProgIdx = o.ProgIdx;
                t.Hi32 = o.Hi32;
                t.StableId = stableId;
                t.Seed = seed;
                t.PrevPos = o.HeadPos;
                t.CurPos = o.HeadPos;
                t.Velocity = Vector3.zero;
                t.PrevAlpha = o.Alpha;
                t.CurAlpha = o.Alpha;
                t.HeadWidth = o.HeadWidth > 0.05f ? o.HeadWidth : DefaultHeadWidth(o.ProgIdx);
                t.Hue = ComputeInitialHue(seed, o.ProgIdx, o.HasTrailRgb, o.TrailRgb);
                t.Age = 0f;
                t.HasPrev = false;
                t.HasHeroFlare = o.HasHeroFlare;
                t.JustSpawned = true;
                t.SpawnObservedIdx = oi;
                t.MissingUpdates = 0;
                t.LastSeenUpdate = captureUpdate;
                t.Handle = default;
                t.LastRenderPos = o.HeadPos;
                t.LastRenderAlpha = o.Alpha;
                _activeCount++;
            }
        }

        /// <summary>
        /// Review (B197): re-maps draw indices for a re-read of the same update (e.g. EffectDrawView.Rereads /
        /// FxOwnerRetakes) against the already-active tracked slots without mutating PrevPos, Velocity or MissingUpdates.
        /// </summary>
        internal void RemapDraws(EffectDrawView.Frame frame, Func<int, string?> idOf)
        {
            int obsCount = Extract(frame, idOf);
            _refused = 0;
            for (int i = 0; i < obsCount; i++) { _obsMatched[i] = false; _obsSlot[i] = -1; }
            for (int i = 0; i < _maxTracked; i++) _trkMatched[i] = false;
            if (_activeCount == 0 || obsCount == 0) return;

            float warpGateSq = BaseHi32WarpGate * BaseHi32WarpGate;
            for (int gracePass = 0; gracePass < 2; gracePass++)
            {
                for (int ti = 0; ti < _maxTracked; ti++)
                {
                    ref readonly var t = ref _tracked[ti];
                    if (!t.Active || _trkMatched[ti] || t.Hi32 == 0) continue;
                    bool isGrace = t.MissingUpdates > 0;
                    if ((gracePass == 0) == isGrace) continue;
                    for (int oi = 0; oi < obsCount; oi++)
                    {
                        if (_obsMatched[oi]) continue;
                        ref readonly var o = ref _observed[oi];
                        if (o.ProgIdx != t.ProgIdx || o.Hi32 != t.Hi32) continue;
                        if ((o.HeadPos - t.CurPos).sqrMagnitude <= warpGateSq)
                        {
                            _trkMatched[ti] = true;
                            _obsMatched[oi] = true;
                            _obsSlot[oi] = ti;
                        }
                        break;
                    }
                }
            }

            int uTrk = 0;
            for (int ti = 0; ti < _maxTracked; ti++)
                if (_tracked[ti].Active && !_trkMatched[ti]) _unmatchedTrk[uTrk++] = ti;
            int uObs = 0;
            if (uTrk > 0)
                for (int oi = 0; oi < obsCount; oi++)
                    if (!_obsMatched[oi]) _unmatchedObs[uObs++] = oi;
            float nnGateSq = BaseNnGate * BaseNnGate;
            while (uTrk > 0 && uObs > 0)
            {
                int bestUi = -1, bestUj = -1;
                float bestDistSq = float.MaxValue;
                for (int ui = 0; ui < uTrk; ui++)
                {
                    int ti = _unmatchedTrk[ui];
                    ref readonly var t = ref _tracked[ti];
                    for (int uj = 0; uj < uObs; uj++)
                    {
                        int oi = _unmatchedObs[uj];
                        ref readonly var o = ref _observed[oi];
                        if (o.ProgIdx != t.ProgIdx) continue;
                        float d2 = (o.HeadPos - t.CurPos).sqrMagnitude;
                        if (d2 > nnGateSq || d2 >= bestDistSq) continue;
                        bestDistSq = d2;
                        bestUi = ui;
                        bestUj = uj;
                    }
                }
                if (bestUi < 0) break;
                int bestTi = _unmatchedTrk[bestUi];
                int bestOi = _unmatchedObs[bestUj];
                _trkMatched[bestTi] = true;
                _obsMatched[bestOi] = true;
                _obsSlot[bestOi] = bestTi;
                _unmatchedTrk[bestUi] = _unmatchedTrk[--uTrk];
                _unmatchedObs[bestUj] = _unmatchedObs[--uObs];
            }
        }

        internal void ClearDraws() { _drawCount = 0; _observedCount = 0; _refused = 0; }

        internal int CopyTrackedSnapshot(TrackedSnapshot[] dst)
        {
            int written = 0;
            for (int i = 0; i < _maxTracked && written < dst.Length; i++)
            {
                ref readonly var t = ref _tracked[i];
                if (!t.Active) continue;
                dst[written++] = new TrackedSnapshot(t.LastRenderPos, t.LastRenderAlpha, t.CurPos, t.HasPrev ? t.PrevPos : t.CurPos,
                    t.CurAlpha, t.ProgIdx, t.Hi32, t.MissingUpdates);
            }
            return written;
        }

        internal int CopyObservedCards(ObservedCard[] dst)
        {
            int n = Math.Min(_observedCount, dst.Length);
            for (int i = 0; i < n; i++) dst[i] = _observed[i];
            return n;
        }

        private int FindOrAddGroup(ref int groupCount, int progIdx, uint hi32)
        {
            for (int i = 0; i < groupCount; i++)
                if (_groups[i].ProgIdx == progIdx && _groups[i].Hi32 == hi32) return i;
            if (groupCount >= _maxObserved) return -1;
            int idx = groupCount++;
            _groups[idx] = new GroupAccum
            {
                ProgIdx = progIdx,
                Hi32 = hi32,
                SeedOffset = idx * MaxSeedTrailPoints,
            };
            return idx;
        }

        private int AllocateTrackedSlot()
        {
            int missingPick = -1;
            int maxMissing = 0;
            int oldestPick = -1;
            float maxAge = -1f;
            int fallbackPick = 0;
            for (int i = 0; i < _maxTracked; i++)
            {
                if (!_tracked[i].Active) return i;
                if (_tracked[i].JustSpawned) continue;
                if (_tracked[i].MissingUpdates > maxMissing) { maxMissing = _tracked[i].MissingUpdates; missingPick = i; }
                if (_tracked[i].Age > maxAge) { maxAge = _tracked[i].Age; oldestPick = i; }
                fallbackPick = i;
            }
            if (!_evictWhenFull) return -1;
            int evict = missingPick >= 0 ? missingPick : oldestPick >= 0 ? oldestPick : fallbackPick;
            if (_tracked[evict].Handle.IsValid && _retiredCount < _retiredHandles.Length)
                _retiredHandles[_retiredCount++] = _tracked[evict].Handle;
            _tracked[evict].Active = false;
            _tracked[evict].Handle = default;
            _activeCount--;
            return evict;
        }

        private static void ApplyMatch(ref TrackedFly t, in ObservedCard o, uint captureUpdate)
        {
            uint gap = ComputeGap(t.LastSeenUpdate, captureUpdate);
            t.PrevPos = t.CurPos;
            t.PrevAlpha = t.CurAlpha;
            t.Velocity = (o.HeadPos - t.CurPos) / gap;
            t.CurPos = o.HeadPos;
            t.CurAlpha = o.Alpha;
            if (o.HeadWidth > 0.05f)
                t.HeadWidth = t.HeadWidth > 0.05f ? Mathf.Lerp(t.HeadWidth, o.HeadWidth, 0.35f) : o.HeadWidth;
            t.HasPrev = true;
            if (o.Hi32 != 0) t.Hi32 = o.Hi32;
            t.HasHeroFlare |= o.HasHeroFlare;
            t.MissingUpdates = 0;
            t.LastSeenUpdate = captureUpdate;
        }

        private static uint ComputeGap(uint lastSeenUpdate, uint captureUpdate)
        {
            if (captureUpdate <= lastSeenUpdate) return 1u;
            uint diff = captureUpdate - lastSeenUpdate;
            return diff > 9u ? 9u : diff;
        }

        private static uint ComputeSeed(int progIdx, uint hi32, uint stableId, uint salt)
        {
            uint basis = hi32 != 0 ? hi32 : stableId;
            return PyreFlight.Hash(basis, (uint)progIdx, salt) | 1u;
        }

        /// <summary>
        /// Lane B197: whether draw <paramref name="draw"/> of the last ingested capture belongs to a card a fly
        /// stands in for (so the game's draw may be hidden). False for a card the tracker refused (full) and for
        /// draws that made no card (a dead tail with no visible puff: hiding it changes nothing either way).
        /// </summary>
        internal bool DrawTracked(int draw)
        {
            if ((uint)draw >= (uint)_drawCount) return false;
            int g = _drawGroup[draw];
            if (g >= 0)
            {
                int o = _groupObs[g];
                return o >= 0 && _obsSlot[o] >= 0;
            }
            int n = _drawObsCount[draw];
            if (n <= 0) return false;
            int first = _drawObsFirst[draw];
            for (int k = 0; k < n; k++) if (_obsSlot[first + k] < 0) return false;
            return true;
        }

        private static float ComputeInitialHue(uint seed, int progIdx, bool hasRgb, Color rgb)
        {
            float baseHue = PyreFlight.Rand(seed, (uint)progIdx, 7);
            if (!hasRgb) return baseHue;
            Color.RGBToHSV(rgb, out float h, out float s, out _);
            if (s <= 0.25f) return baseHue;
            return Mathf.Repeat(Mathf.Lerp(baseHue, h, 0.25f), 1f);
        }

        /// <summary>Lane B249: keyed groups refused as scattered glints (<see cref="MaxHeadSpreadInWidths"/>) since start.</summary>
        internal int ScatteredGroups { get; private set; }

        /// <summary>Lane B249: whether head quads whose centres span <paramref name="extent"/> (their bounding box), the
        /// smallest <paramref name="minWidth"/> wide, are too far apart to be one fly.</summary>
        internal static bool ScatteredHeads(Vector3 extent, float minWidth)
            => extent.magnitude > MaxHeadSpreadInWidths * Mathf.Max(minWidth, MinScatterWidth);

        private static float DefaultHeadWidth(int progIdx) => progIdx == 1 ? 2.6f : progIdx == 2 ? 1.0f : 1.5f;

        private static bool IsFiniteColor(Color c) =>
            !float.IsNaN(c.r) && !float.IsInfinity(c.r)
            && !float.IsNaN(c.g) && !float.IsInfinity(c.g)
            && !float.IsNaN(c.b) && !float.IsInfinity(c.b)
            && !float.IsNaN(c.a) && !float.IsInfinity(c.a)
            && c.r >= -0.01f && c.r <= 4f
            && c.g >= -0.01f && c.g <= 4f
            && c.b >= -0.01f && c.b <= 4f
            && c.a >= -0.01f && c.a <= 4f;

        private static bool TryExtractQuad(
            EffectDrawView.Frame frame,
            in EffectDrawView.Draw d,
            int idxBase,
            bool requireAlpha,
            out Vector3 centroid,
            out float width,
            out Color color)
        {
            centroid = default;
            width = 0f;
            color = default;
            if (idxBase < 0 || idxBase + 6 > frame.Indices.Length) return false;

            int i0 = frame.Indices[idxBase + 0];
            int i1 = frame.Indices[idxBase + 1];
            int i2 = frame.Indices[idxBase + 2];
            int i3 = frame.Indices[idxBase + 3];
            int i4 = frame.Indices[idxBase + 4];
            int i5 = frame.Indices[idxBase + 5];

            // Skip culled (0,0,0,0,0,0) and zero-triangle degenerate slots.
            bool triADegen = i0 == i1 || i1 == i2 || i0 == i2;
            bool triBDegen = i3 == i4 || i4 == i5 || i3 == i5;
            if (triADegen && triBDegen) return false;

            int maxLocal = d.Vertices;
            if ((uint)i0 >= (uint)maxLocal || (uint)i1 >= (uint)maxLocal || (uint)i2 >= (uint)maxLocal
                || (uint)i3 >= (uint)maxLocal || (uint)i4 >= (uint)maxLocal || (uint)i5 >= (uint)maxLocal)
                return false;

            int vBase = d.First;
            if (vBase < 0 || vBase + maxLocal > frame.Positions.Length || vBase + maxLocal > frame.Colours.Length)
                return false;

            Vector3 pa0 = default, pa1 = default, pa2 = default;
            Vector3 pb0 = default, pb1 = default, pb2 = default;
            float area2 = 0f;
            if (!triADegen)
            {
                pa0 = frame.Positions[vBase + i0];
                pa1 = frame.Positions[vBase + i1];
                pa2 = frame.Positions[vBase + i2];
                if (!EffectDrawView.ValidPoint(pa0) || !EffectDrawView.ValidPoint(pa1) || !EffectDrawView.ValidPoint(pa2))
                    return false;
                area2 += Vector3.Cross(pa1 - pa0, pa2 - pa0).magnitude;
            }
            if (!triBDegen)
            {
                pb0 = frame.Positions[vBase + i3];
                pb1 = frame.Positions[vBase + i4];
                pb2 = frame.Positions[vBase + i5];
                if (!EffectDrawView.ValidPoint(pb0) || !EffectDrawView.ValidPoint(pb1) || !EffectDrawView.ValidPoint(pb2))
                    return false;
                area2 += Vector3.Cross(pb1 - pb0, pb2 - pb0).magnitude;
            }
            if (!(area2 > MinArea2)) return false;

            int u0, u1, u2;
            int u3 = -1;
            if (triADegen)
            {
                u0 = i3; u1 = i4; u2 = i5;
            }
            else
            {
                u0 = i0; u1 = i1; u2 = i2;
                if (!triBDegen)
                {
                    if (i3 != u0 && i3 != u1 && i3 != u2) u3 = i3;
                    else if (i4 != u0 && i4 != u1 && i4 != u2) u3 = i4;
                    else if (i5 != u0 && i5 != u1 && i5 != u2) u3 = i5;
                }
            }

            Color c0 = frame.Colours[vBase + u0];
            if (!IsFiniteColor(c0)) return false;
            if (requireAlpha && c0.a <= MinAlpha) return false;

            if (u3 >= 0)
            {
                Vector3 p0 = frame.Positions[vBase + u0];
                Vector3 p1 = frame.Positions[vBase + u1];
                Vector3 p2 = frame.Positions[vBase + u2];
                Vector3 p3 = frame.Positions[vBase + u3];
                centroid = (p0 + p1 + p2 + p3) * 0.25f;
                float maxD2 = (p1 - p0).sqrMagnitude;
                float d2 = (p2 - p0).sqrMagnitude; if (d2 > maxD2) maxD2 = d2;
                d2 = (p3 - p0).sqrMagnitude; if (d2 > maxD2) maxD2 = d2;
                d2 = (p2 - p1).sqrMagnitude; if (d2 > maxD2) maxD2 = d2;
                d2 = (p3 - p1).sqrMagnitude; if (d2 > maxD2) maxD2 = d2;
                d2 = (p3 - p2).sqrMagnitude; if (d2 > maxD2) maxD2 = d2;
                width = Mathf.Sqrt(maxD2) * 0.70710678f;
            }
            else
            {
                centroid = (!triADegen ? (pa0 + pa1 + pa2) : (pb0 + pb1 + pb2)) * (1f / 3f);
                width = Mathf.Sqrt(0.5f * area2);
            }
            color = c0;
            return true;
        }
    }
}
