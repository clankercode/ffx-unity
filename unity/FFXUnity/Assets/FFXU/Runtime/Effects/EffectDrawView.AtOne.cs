// FFXU (lane B43, always-1x): the always-1x list's effects played at the game's normal rate whatever its speed.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.Rendering;

namespace FFXU.Runtime.Effects
{
    /// <summary>
    /// Lane B43: the play head of an always-1x effect above 1×, in game ticks of the states the game made. It moves 30
    /// ticks a wall second through the states kept (blending between two), so the flames move as fast as at 1×. The game
    /// runs ahead meanwhile; after a stretch of <see cref="SegmentTicks"/> the head jumps to the newest state, with a
    /// cross-fade of <see cref="FadeSeconds"/> from where it was (both sides go on playing during it), so it never falls
    /// further behind than a stretch and the jump shows as no seam. It never shows a state the game didn't make, and it
    /// waits at the newest when the game is slower than 1×. Held (paused, the Esc menu), it stands still.
    /// </summary>
    internal struct AtOnePlayhead
    {
        internal const double TicksASecond = 30, SegmentTicks = 90, FadeSeconds = .2, JumpMin = 15;

        /// <summary>The tick shown, the tick faded out of during a jump, and where this stretch began.</summary>
        internal double Head, Old, SegStart, Fade;
        internal bool Running, Fading;
        /// <summary>For the checks: the ticks the head has played through (jumps not counted), and the jumps.</summary>
        internal double Advanced;
        internal int Jumps;

        internal void Start(double ticks) { Head = Old = SegStart = ticks; Running = true; Fading = false; Fade = 1; }
        internal void Stop() { Running = false; Fading = false; Fade = 1; }

        /// <summary>Lane B331: cross-fades to <paramref name="newest"/> when a newly classified flickering light joins mid-room.</summary>
        internal void JumpToNewest(double newest)
        {
            if (!Running || newest <= Head) return;
            Old = Head; Head = SegStart = newest; Fade = 0; Fading = true; Jumps++;
        }

        /// <summary>A drawn frame <paramref name="dt"/> wall seconds after the last; <paramref name="newest"/> is the ticks of the newest state kept.</summary>
        internal void Advance(double dt, bool held, double newest)
        {
            if (!Running || held || dt <= 0) return;
            double step = dt * TicksASecond, head = Math.Min(Head + step, Math.Max(newest, Head));
            Advanced += head - Head; Head = head;
            if (Fading)
            {
                Old += step;
                Fade += dt / FadeSeconds;
                if (Fade >= 1) { Fade = 1; Fading = false; }
                return;
            }
            if (Head - SegStart >= SegmentTicks && newest - Head > JumpMin)
            {
                Old = Head; Head = SegStart = newest; Fade = 0; Fading = true; Jumps++;
            }
        }

        /// <summary>The share of the picture that is the head's (the rest is the old side's, during a jump).</summary>
        internal float HeadWeight => Fading ? (float)Math.Min(Math.Max(Fade, 0), 1) : 1;
    }

    public sealed partial class EffectDrawView
    {
        /// <summary>The most states kept: a stretch and a margin at one tick an update.</summary>
        private const int AtKept = 160;
        private readonly List<(Frame Frame, double Ticks, uint Update)> _atStates = new(AtKept);
        private readonly Stack<Frame> _atPool = new();
        private Frame _atLatest = new(), _atMix = new(), _atSpare = new(0, 0);
        private double _atLatestTicks = double.NaN;
        private uint _atLatestUpdate;
        private AtOnePlayhead _atHead;
        private bool _atActive, _atRetry;
        private readonly Mesh _atMesh = new Mesh { name = "FFX FXDR always 1x" };
        private readonly MaterialPropertyBlock _atProps = new();
        private Vector3[] _atStartPositions = new Vector3[1024];
        private Vector4[] _atStartColours = new Vector4[1024];
        private float _atBlendWeight = 1f;
        private bool _atGpuBlended;
        private double _atUploadedTickA = double.NaN, _atUploadedTickB = double.NaN, _atUploadedFade = double.NaN;
        private uint _atUploadedUpdateA, _atUploadedUpdateB;
        private int _atMeshUploads;
        private int[] _atIndices = new int[1024];
        private readonly List<(Material Material, int Pass, int First, int Count, MeshTopology Topology)> _atParts = new(32);
        // the game ticks of the last snapshots, by update (a capture is of one of them)
        private readonly (uint Update, double Ticks)[] _ticks = new (uint, double)[16];
        private int _ticksNext;
        private double _lastShownTicks = double.NaN, _atBypassTicks;
        private readonly Dictionary<(ulong, int), int> _atAt = new(256);
        private readonly Dictionary<ulong, int> _atNth = new(256);
        private TextureFetcher _atFetch;
        // lane B331: runtime flickering-light rule (zero allocations per capture)
        private readonly FlickerLightClassifier _flicker = new();
        private Func<int, bool> _placedByMatrixFn;
        // lane B423 (replaces B331's key and program sets): a draw whose ppp object is gone before fxowner's update-end
        // snapshot has no owner (a particle born and gone between two updates, or drawn in the update it dies). Its
        // effect is the one whose draws of the same ppp program (the key's low word) were nearest, which the room keeps
        // from the owned draws of every capture while the setting is on, at every speed. Nothing here is cleared by a
        // speed switch or a newly found light, and nothing fills up: only a new room starts it again. B331 kept the
        // particles' own keys (a new one for every particle, 512 at most, never pruned: full within a second at ×3 in
        // mtgz07, after which every new particle of a held light went to the game's clock) and cleared them on each
        // switch, which is why going to ×1 and back "fixed" it for a few seconds.
        private struct ProgPlace
        {
            public uint Prog;
            public string Id;
            public Vector3 Min, Max;
            // its last owned draw was taken by a look that stands in for it (falls, underwater, a replacement)
            public bool Replaced;
            public int Next;
        }
        private const int MaxPlaces = 4096;
        private ProgPlace[] _places = new ProgPlace[256];
        private int _placeCount;
        private readonly Dictionary<uint, int> _placeHead = new(256);

        private bool PlacedByMatrixAt(int drawIndex) => _owners.PlacedByMatrixAt(drawIndex);
        private bool IsAtOneEffect(string id) => AlwaysAtOne.Effect(id) || _flicker.IsFlickering(id);
        /// <summary>Whether draw <paramref name="d"/> of frame <paramref name="f"/> (owner <paramref name="id"/>, null: none) plays on the 1x clock.</summary>
        private bool IsAtOneDraw(string id, Frame f, in Draw d)
        {
            if (id != null) return IsAtOneEffect(id);
            if (d.Key == 0) return false;
            if (!FirstPoint(f, d, out var at)) return HeldByProgram((uint)d.Key);
            string owner = PlaceOwner((uint)d.Key, at, out bool replaced);
            return owner != null && !replaced && IsAtOneEffect(owner);
        }

        /// <summary>A draw without a place to go by: on the 1x clock when every effect seen drawing its program is.</summary>
        private bool HeldByProgram(uint prog)
        {
            if (!_placeHead.TryGetValue(prog, out int at)) return false;
            for (; at >= 0; at = _places[at].Next)
                if (_places[at].Replaced || !IsAtOneEffect(_places[at].Id)) return false;
            return true;
        }

        private static bool FirstPoint(Frame f, in Draw d, out Vector3 point)
        {
            int end = Math.Min(d.First + Math.Min(d.VisibleVertices, 4), f.Positions?.Length ?? 0);
            for (int v = Math.Max(d.First, 0); v < end; v++)
            {
                point = f.Positions[v];
                if (ValidPoint(point)) return true;
            }
            point = default;
            return false;
        }

        /// <summary>The effect whose draws of <paramref name="prog"/> came nearest <paramref name="point"/> in this room (null: none seen).</summary>
        private string PlaceOwner(uint prog, Vector3 point, out bool replaced)
        {
            replaced = false;
            if (!_placeHead.TryGetValue(prog, out int at)) return null;
            string best = null;
            float bestDistance = float.MaxValue, bestSize = float.MaxValue;
            for (; at >= 0; at = _places[at].Next)
            {
                ref var e = ref _places[at];
                float dx = Mathf.Max(0f, Mathf.Max(e.Min.x - point.x, point.x - e.Max.x));
                float dy = Mathf.Max(0f, Mathf.Max(e.Min.y - point.y, point.y - e.Max.y));
                float dz = Mathf.Max(0f, Mathf.Max(e.Min.z - point.z, point.z - e.Max.z));
                float distance = dx * dx + dy * dy + dz * dz;
                float size = (e.Max - e.Min).sqrMagnitude;
                if (distance < bestDistance || (distance == bestDistance && size < bestSize))
                {
                    best = e.Id; replaced = e.Replaced; bestDistance = distance; bestSize = size;
                }
            }
            return best;
        }

        /// <summary>Lane B423: notes where each owned draw of the capture is, by its effect and ppp program. No allocations once the room's pairs are known.</summary>
        private void LearnPlaces()
        {
            string level = _level ?? "";
            var draws = Capture.Draws;
            for (int i = 0; i < draws.Count; i++)
            {
                var d = draws[i];
                if (d.Key == 0) continue;
                string id = _owners.IdAt(i, level);
                if (id == null || !FirstPoint(Capture, d, out var point)) continue;
                uint prog = (uint)d.Key;
                bool known = _placeHead.TryGetValue(prog, out int head);
                int at = known ? head : -1;
                while (at >= 0 && !string.Equals(_places[at].Id, id, StringComparison.Ordinal)) at = _places[at].Next;
                if (at < 0)
                {
                    if (_placeCount >= MaxPlaces) continue;
                    if (_placeCount == _places.Length) Array.Resize(ref _places, Math.Min(MaxPlaces, _places.Length * 2));
                    at = _placeCount++;
                    _places[at] = new ProgPlace { Prog = prog, Id = id, Min = point, Max = point, Next = known ? head : -1 };
                    _placeHead[prog] = at;
                }
                ref var e = ref _places[at];
                e.Min = Vector3.Min(e.Min, point);
                e.Max = Vector3.Max(e.Max, point);
                e.Replaced = IsAtOneEffect(id) && AtOneReplaced(i, id, d);
            }
        }
        private bool AtOneReplaced(int drawIndex, string id, Draw d) =>
            FallTaken(id, d)
            || (Looks.Underwater.UnderwaterRuntime.Replaces && IsUnderwaterOverlay(id, d, out _))
            || Remaster.EffectReplacements.IsSkipped(id, FxOwner(drawIndex))
            || Remaster.EffectReplacements.IsDrawSkipped(drawIndex);

        private void FlickerReset()
        {
            _flicker.Reset();
            for (int i = 0; i < _placeCount; i++) _places[i].Id = null;
            _placeCount = 0;
            _placeHead.Clear();
        }

        /// <summary>Lane B331: runs the flickering-light classifier on the freshly decoded capture and updates AtOne key memory.</summary>
        private void FlickerObserve()
        {
            if (!AlwaysAtOne.On) return;
            _flicker.Observe(Capture, _idOfFn ??= IdOf, _placedByMatrixFn ??= PlacedByMatrixAt);
            // a newly found light joins the 1x clock from this capture on; what was held stays held (lane B423)
            if (_flicker.Changed && _atActive) _pending = true;
            LearnPlaces();
        }

        /// <summary>For the checks: the game ticks the listed effects have played through (30 a wall second whatever the speed).</summary>
        internal double AtOneTicks => _atActive ? _atHead.Advanced : _atBypassTicks;
        /// <summary>For the checks: the update of the state shown, and the jumps to the newest.</summary>
        internal long AtOneSource { get; private set; }
        /// <summary>For the checks: the game ticks of the state shown (at 1×, the capture's).</summary>
        internal double AtOneSourceTicks { get; private set; } = double.NaN;
        internal int AtOneJumps => _atHead.Jumps;
        internal bool AtOneActive => _atActive;

        /// <summary>The always-1x list's draws shown this frame, and a sum over their vertices (the check's measure).</summary>
        internal (int Draws, double Sum) AtOneShown()
        {
            var f = _atActive ? _atMix : Capture;
            int draws = 0;
            double sum = 0;
            for (int i = 0; i < f.Draws.Count; i++)
            {
                if (!_atActive)
                {
                    string id = _owners.IdAt(i, _level ?? "");
                    if (!IsAtOneDraw(id, f, f.Draws[i]) || AtOneReplaced(i, id, f.Draws[i])) continue;
                }
                var d = f.Draws[i];
                draws++;
                int visible = d.VisibleVertices;
                bool gpuLerp = _atActive && _atGpuBlended && _atBlendWeight < 1f;
                for (int k = d.First; k < d.First + visible; k++)
                {
                    var p = f.Positions[k];
                    var c = f.Colours[k];
                    if (gpuLerp)
                    {
                        p = Vector3.LerpUnclamped(_atStartPositions[k], p, _atBlendWeight);
                        var sc = _atStartColours[k];
                        c = Color.LerpUnclamped(new Color(sc.x, sc.y, sc.z, sc.w), c, _atBlendWeight);
                    }
                    if (!ValidPoint(p) || Unset(c)) continue;
                    sum += c.a + c.r + p.y * .001;
                }
            }
            return (draws, sum);
        }

        /// <summary>Lane B267: listed always-1x draws in the current capture taken by the Remastered falling-water look.</summary>
        internal int AtOneFallTaken()
        {
            if (!_fallsHidden) return 0;
            int count = 0;
            for (int i = 0; i < Capture.Draws.Count; i++)
            {
                string id = _owners.IdAt(i, _level ?? "");
                if (AlwaysAtOne.Effect(id) && FallTaken(id, Capture.Draws[i])) count++;
            }
            return count;
        }

        private double TicksOf(uint update, Api.Snapshot state)
        {
            foreach (var (u, t) in _ticks) if (u == update && t > 0) return t;
            return state.GameTime * AtOnePlayhead.TicksASecond;
        }

        /// <summary>
        /// Lane B43, once a drawn frame at the start of <see cref="Tick"/>: whether the listed effects play on their own
        /// clock (above 1×, <see cref="AlwaysAtOne.On"/>; a change rebuilds the capture, which leaves them out while
        /// active), the head's step and the mix drawn.
        /// </summary>
        private void AtOneFrame(Api.Snapshot state, double speed, bool levelChanged, bool held, bool fallsChanged)
        {
            if (_ticks[(_ticksNext + _ticks.Length - 1) % _ticks.Length].Update != state.Update)
            {
                _ticks[_ticksNext] = (state.Update, state.GameTime * AtOnePlayhead.TicksASecond);
                _ticksNext = (_ticksNext + 1) % _ticks.Length;
            }
            bool active = AlwaysAtOne.On && UpdateCursor.Steps(speed);
            if (levelChanged || active != _atActive || fallsChanged)
            {
                if (active != _atActive) _pending = true;
                _atActive = active;
                AtOneReset();
                // switched on in the same room (or falling-water toggled while active): the capture shown is the first
                // state, so the listed effects, which Build now leaves out, are drawn this very frame (not from the next capture on)
                if (_atActive && !levelChanged) AtOneTake(state);
            }
            if (!_atActive)
            {
                // at 1× the listed effects are the game's own: their clock is the captures'
                AtOneSource = Capture.Update;
                double t = TicksOf(Capture.Update, state);
                AtOneSourceTicks = t;
                if (!double.IsNaN(_lastShownTicks) && t > _lastShownTicks && t - _lastShownTicks <= 9) _atBypassTicks += t - _lastShownTicks;
                _lastShownTicks = t;
                return;
            }
            if (!_atHead.Running) { _atParts.Clear(); return; }
            int jumps = _atHead.Jumps;
            _atHead.Advance(Time.unscaledDeltaTime, held, _atLatestTicks);
            // a jump: the newest state starts the new stretch (later ones are kept from it on)
            if (_atHead.Jumps != jumps) Keep(_atLatest, _atLatestTicks, _atLatestUpdate);
            Prune();
            AtOneDraw(Capture.Update);
        }

        private void AtOneReset()
        {
            // the kept states go with the room, the stopped effect or the switch: nothing is held for later
            _atStates.Clear(); _atPool.Clear(); _atLatest.Clear(); _atMix.Clear(); _atParts.Clear();
            _atLatestTicks = double.NaN; _atHead.Stop(); _lastShownTicks = double.NaN;
            _atGpuBlended = false; _atBlendWeight = 1f;
            _atUploadedTickA = _atUploadedTickB = _atUploadedFade = double.NaN;
            _atUploadedUpdateA = _atUploadedUpdateB = 0;
        }

        /// <summary>
        /// A new capture while active: its listed draws are the newest state, kept while they are within the stretch
        /// being played. None (the effect stopped, or a script took it away): nothing listed is drawn, as the game has it.
        /// </summary>
        private void AtOneTake(Api.Snapshot state, bool flickerJoined = false) => AtOneTakeAt(TicksOf(Capture.Update, state), flickerJoined);

        private void AtOneTakeAt(double ticks, bool flickerJoined = false)
        {
            if (!_atActive) return;
            if (_growthAppliedRevision != Revision || _growthAppliedUpdate != Capture.Update) ApplyGrowthHold();
            _atLatest.Clear();
            for (int i = 0; i < Capture.Draws.Count; i++)
            {
                string id = _owners.IdAt(i, _level);
                if (IsAtOneDraw(id, Capture, Capture.Draws[i]) && !AtOneReplaced(i, id, Capture.Draws[i])) CopyDraw(Capture, Capture.Draws[i], _atLatest);
            }
            if (_atLatest.Draws.Count == 0) { if (_atHead.Running) _atEmptyResets++; AtOneReset(); return; }
            // lane B261: withhold held tail slots so AppendBlend never blends from them on the next state
            GrowthHold.WithholdHeld(_atLatest.Draws, _atLatest.Positions);
            // lane B479: nor from vertices no primitive the always-1x mix draws uses
            GrowthHold.WithholdUndrawn(_atLatest, _atLatest.Positions, atOne: true);
            // the game's clock went back in the same room (a load, a script's pin): start again from this state, or
            // every newer capture would be refused and the effect would stand still
            if (!double.IsNaN(_atLatestTicks) && ticks < _atLatestTicks)
            {
                var latest = _atLatest; _atLatest = _atSpare; _atSpare = latest;
                AtOneReset();
                CopyFrame(_atSpare, _atLatest);
            }
            if (!double.IsNaN(_atLatestTicks) && ticks <= _atLatestTicks) return;
            _atLatestTicks = ticks; _atLatestUpdate = Capture.Update;
            if (!_atHead.Running)
            {
                _atStarts++;
                _atHead.Start(ticks); Keep(_atLatest, ticks, Capture.Update);
                // drawn from this frame on (AtOneFrame has already run this frame)
                AtOneDraw(Capture.Update);
                return;
            }
            if (flickerJoined)
            {
                // lane B331: a newly classified light joined mid-room; keep this state and cross-fade to it so the
                // light does not disappear while the playhead finishes playing older states that lacked it
                Keep(_atLatest, ticks, Capture.Update);
                _atHead.JumpToNewest(ticks);
                AtOneDraw(Capture.Update);
                return;
            }
            if (ticks <= Math.Max(_atHead.Head, _atHead.SegStart + AtOnePlayhead.SegmentTicks) + 2 * AtOnePlayhead.JumpMin)
                Keep(_atLatest, ticks, Capture.Update);
        }

        private void Keep(Frame from, double ticks, uint update)
        {
            if (_atStates.Count > 0 && _atStates[_atStates.Count - 1].Ticks >= ticks) return;
            if (_atStates.Count >= AtKept) { _atPool.Push(_atStates[0].Frame); _atStates.RemoveAt(0); }
            // sized for the listed draws (a few thousand vertices), not a whole capture's 8192
            var f = _atPool.Count > 0 ? _atPool.Pop() : new Frame(from.VertexCount, from.IndexCount);
            CopyFrame(from, f);
            _atStates.Add((f, ticks, update));
        }

        /// <summary>Drops the states before the one each side of the picture is at.</summary>
        private void Prune()
        {
            double least = _atHead.Fading ? Math.Min(_atHead.Old, _atHead.Head) : _atHead.Head;
            while (_atStates.Count > 1 && _atStates[1].Ticks <= least) { _atPool.Push(_atStates[0].Frame); _atStates.RemoveAt(0); }
        }

        private static void CopyDraw(Frame from, Draw d, Frame to)
        {
            var c = d;
            c.First = to.VertexCount; c.IndexFirst = to.IndexCount;
            to.VertexCount += d.Vertices; to.IndexCount += d.IndexCount;
            Grow(ref to.Positions, to.VertexCount); Grow(ref to.Colours, to.VertexCount); Grow(ref to.Uvs, to.VertexCount); Grow(ref to.Indices, to.IndexCount);
            Array.Copy(from.Positions, d.First, to.Positions, c.First, d.Vertices);
            Array.Copy(from.Colours, d.First, to.Colours, c.First, d.Vertices);
            Array.Copy(from.Uvs, d.First, to.Uvs, c.First, d.Vertices);
            Array.Copy(from.Indices, d.IndexFirst, to.Indices, c.IndexFirst, d.IndexCount);
            if (d.BlendAt >= 0)
            {
                Grow(ref to.Blends, to.BlendCount + 8);
                Array.Copy(from.Blends, d.BlendAt, to.Blends, to.BlendCount, 8);
                c.BlendAt = to.BlendCount; to.BlendCount += 8;
            }
            to.Draws.Add(c);
        }

        private static void CopyFrame(Frame from, Frame to)
        {
            to.Clear();
            foreach (var d in from.Draws) CopyDraw(from, d, to);
        }

        /// <summary>
        /// Appends the listed draws as they are at tick <paramref name="at"/> to the mix: the state kept at or before it,
        /// blended toward the next one by where <paramref name="at"/> falls between them, at <paramref name="share"/> of
        /// their strength (a jump's cross-fade). Returns the update of the state at or before it.
        /// </summary>
        private uint AppendAt(double at, float share)
        {
            int i = 0;
            while (i + 1 < _atStates.Count && _atStates[i + 1].Ticks <= at) i++;
            var (a, ta, update) = _atStates[i];
            if (share >= .5f) AtOneSourceTicks = ta;
            if (i + 1 >= _atStates.Count || at <= ta) { AppendBlend(a, a, 1, 1, share); return update; }
            var (b, tb, _) = _atStates[i + 1];
            AppendBlend(a, b, (float)((at - ta) / (tb - ta)), tb - ta, share);
            return update;
        }

        /// <summary>
        /// B's draws, each vertex of a draw that matches one of A's (the same key, its n-th, the same vertex count and
        /// texture) moved from A's place and colour by <paramref name="w"/>. Lane B36's rule (EffectBlend.Starts): the warp
        /// limit times the ticks between them, checked a particle at a time (EffectBlend.Group), so a particle born,
        /// killed or matched to another one between A and B is drawn where B has it, never smeared across the jump.
        /// </summary>
        private void AppendBlend(Frame a, Frame b, float w, double span, float share)
        {
            _atAt.Clear(); _atNth.Clear();
            for (int i = 0; i < a.Draws.Count; i++)
            {
                var x = a.Draws[i];
                _atNth.TryGetValue(x.Key, out int n); _atNth[x.Key] = n + 1;
                _atAt[(x.Key, n)] = i;
            }
            _atNth.Clear();
            float warp2 = WarpDistance * (float)Math.Max(span, 1);
            warp2 *= warp2;
            foreach (var src in b.Draws)
            {
                _atNth.TryGetValue(src.Key, out int n); _atNth[src.Key] = n + 1;
                CopyDraw(b, src, _atMix);
                var d = _atMix.Draws[_atMix.Draws.Count - 1];
                if (w < 1 && d.Key != 0 && _atAt.TryGetValue((d.Key, n), out int j) && a.Draws[j] is var m
                    && m.Vertices == d.Vertices && m.Texture == d.Texture)
                {
                    int group = EffectBlend.Group(in d);
                    if (group <= 4 || !EffectBlend.TrianglesScrambled(_atMix, in d, a.Positions, a.Colours, m.First, null, 0, useFlags: false))
                    {
                        for (int g = 0; g + group <= d.Vertices; g += group)
                        {
                            bool jumped = false;
                            for (int k = g; k < g + group && !jumped; k++)
                            {
                                var p = a.Positions[m.First + k];
                                var bp = _atMix.Positions[d.First + k];
                                // B479 review: a target WithholdUndrawn left NeverBlend is not drawn, not a jump
                                jumped = Blendable(p, a.Colours[m.First + k]) && ValidPoint(bp) && (bp - p).sqrMagnitude > warp2;
                            }
                            if (jumped) continue;
                            for (int k = g; k < g + group; k++)
                            {
                                var p = a.Positions[m.First + k];
                                var c = a.Colours[m.First + k];
                                var bp = _atMix.Positions[d.First + k];
                                var bc = _atMix.Colours[d.First + k];
                                if (!Blendable(p, c) || !Blendable(bp, bc)) continue;
                                _atMix.Positions[d.First + k] = Vector3.LerpUnclamped(p, bp, w);
                                _atMix.Colours[d.First + k] = Color.LerpUnclamped(c, bc, w);
                            }
                        }
                    }
                }
                if (share >= 1) continue;
                // a cross-fade: an alpha-weighted draw by its alpha, an additive one by its colour too
                bool byAlpha = LookOf(d, _atMix.Blends).Src == BlendMode.SrcAlpha;
                int visible = d.VisibleVertices;
                for (int k = d.First; k < d.First + visible; k++)
                {
                    var c = _atMix.Colours[k];
                    _atMix.Colours[k] = byAlpha ? new Color(c.r, c.g, c.b, c.a * share) : new Color(c.r * share, c.g * share, c.b * share, c.a * share);
                }
            }
        }

        /// <summary>
        /// Lane B331: fills <see cref="_atMix"/> with <paramref name="b"/> and <see cref="_atStartPositions"/>/<see cref="_atStartColours"/>
        /// with matched vertices from <paramref name="a"/> (or <paramref name="b"/> itself where unmatched/jumped), so
        /// ClassicEffect.shader's GPU blend (<c>_ffx_fx_t</c> via <see cref="_atProps"/>) interpolates every frame inside
        /// the 30 Hz bracket without rebuilding or re-uploading <see cref="_atMesh"/> on every rendered frame.
        /// </summary>
        private void AppendGpuPair(Frame a, Frame b, bool hasNext, double span)
        {
            _atAt.Clear(); _atNth.Clear();
            if (hasNext)
            {
                for (int i = 0; i < a.Draws.Count; i++)
                {
                    var x = a.Draws[i];
                    _atNth.TryGetValue(x.Key, out int n); _atNth[x.Key] = n + 1;
                    _atAt[(x.Key, n)] = i;
                }
                _atNth.Clear();
            }
            foreach (var src in b.Draws) CopyDraw(b, src, _atMix);
            int verts = _atMix.VertexCount;
            if (verts == 0) return;
            Grow(ref _atStartPositions, verts);
            Grow(ref _atStartColours, verts);
            Array.Copy(_atMix.Positions, 0, _atStartPositions, 0, verts);
            MemoryMarshal.Cast<Color, Vector4>(_atMix.Colours.AsSpan(0, verts)).CopyTo(_atStartColours);
            if (!hasNext) return;
            float warp2 = WarpDistance * (float)Math.Max(span, 1);
            warp2 *= warp2;
            for (int di = 0; di < _atMix.Draws.Count; di++)
            {
                var d = _atMix.Draws[di];
                _atNth.TryGetValue(d.Key, out int n); _atNth[d.Key] = n + 1;
                if (d.Key == 0 || !_atAt.TryGetValue((d.Key, n), out int j)) continue;
                var m = a.Draws[j];
                if (m.Vertices != d.Vertices || m.Texture != d.Texture) continue;
                int group = EffectBlend.Group(in d);
                if (group > 4 && EffectBlend.TrianglesScrambled(_atMix, in d, a.Positions, a.Colours, m.First, null, 0, useFlags: false))
                    continue;
                for (int g = 0; g + group <= d.Vertices; g += group)
                {
                    bool jumped = false;
                    for (int k = g; k < g + group && !jumped; k++)
                    {
                        var p = a.Positions[m.First + k];
                        var bp = _atMix.Positions[d.First + k];
                        // B479 review: a target WithholdUndrawn left NeverBlend is not drawn, not a jump
                        jumped = Blendable(p, a.Colours[m.First + k]) && ValidPoint(bp) && (bp - p).sqrMagnitude > warp2;
                    }
                    if (jumped) continue;
                    for (int k = g; k < g + group; k++)
                    {
                        var p = a.Positions[m.First + k];
                        var c = a.Colours[m.First + k];
                        var bp = _atMix.Positions[d.First + k];
                        var bc = _atMix.Colours[d.First + k];
                        if (!Blendable(p, c) || !Blendable(bp, bc)) continue;
                        _atStartPositions[d.First + k] = p;
                        _atStartColours[d.First + k] = new Vector4(c.r, c.g, c.b, c.a);
                    }
                }
            }
        }

        /// <summary>The listed draws as drawn now (the head's, and during a jump the old side's fading out), uploaded to their own mesh.</summary>
        private void AtOneDraw(uint fetchUpdate, bool forceCpu = false)
        {
            if (_atStates.Count == 0) { _atMix.Clear(); _atParts.Clear(); _atGpuBlended = false; return; }

            if (!forceCpu && !_atHead.Fading)
            {
                double at = _atHead.Head;
                int idx = 0;
                while (idx + 1 < _atStates.Count && _atStates[idx + 1].Ticks <= at) idx++;
                var (a, ta, updateA) = _atStates[idx];
                bool hasNext = idx + 1 < _atStates.Count && at > ta;
                var (b, tb, updateB) = hasNext ? _atStates[idx + 1] : (a, ta, updateA);
                AtOneSource = updateA;
                AtOneSourceTicks = ta;
                _atBlendWeight = hasNext && tb > ta ? Mathf.Clamp01((float)((at - ta) / (tb - ta))) : 1f;
                _atProps.SetFloat(FxWeightId, _atBlendWeight);
                if (!_atRetry && _atGpuBlended
                    && _atUploadedTickA == ta && _atUploadedTickB == tb
                    && _atUploadedUpdateA == updateA && _atUploadedUpdateB == updateB)
                    return;

                _atMix.Clear();
                AppendGpuPair(a, b, hasNext, hasNext ? tb - ta : 1.0);
                if (!BuildAtOneParts(fetchUpdate)) { _atGpuBlended = false; return; }
                Sanitise(_atMix.Positions, _atMix.VertexCount);
                Sanitise(_atStartPositions, _atMix.VertexCount);
                Upload(_atMesh, _atMix.Positions, _atMix.Colours, _atMix.Uvs, _atMix.VertexCount, _atIndices, _atParts,
                    _atStartPositions, _atStartColours);
                _atMeshUploads++;
                _atGpuBlended = true;
                _atUploadedTickA = ta; _atUploadedTickB = tb;
                _atUploadedUpdateA = updateA; _atUploadedUpdateB = updateB;
                _atUploadedFade = double.NaN;
                return;
            }

            // Cross-fade path (0.2 s every 3 s jump) or explicit CPU-blend test path: cap cross-fade re-uploads to 60 Hz.
            if (!forceCpu && !_atRetry && !_atGpuBlended && !double.IsNaN(_atUploadedFade)
                && Math.Abs(_atHead.Fade - _atUploadedFade) < (1.0 / 60.0) && _atHead.Fade < 1.0)
                return;

            _atMix.Clear();
            float share = _atHead.HeadWeight;
            AtOneSource = AppendAt(_atHead.Head, share);
            if (_atHead.Fading) AppendAt(_atHead.Old, 1 - share);
            _atGpuBlended = false;
            _atBlendWeight = 1f;
            _atProps.SetFloat(FxWeightId, 1f);
            if (!BuildAtOneParts(fetchUpdate)) return;
            Sanitise(_atMix.Positions, _atMix.VertexCount);
            Upload(_atMesh, _atMix.Positions, _atMix.Colours, _atMix.Uvs, _atMix.VertexCount, _atIndices, _atParts);
            _atMeshUploads++;
            _atUploadedFade = _atHead.Fade;
            _atUploadedTickA = _atUploadedTickB = double.NaN;
        }

        private bool BuildAtOneParts(uint fetchUpdate)
        {
            _atParts.Clear();
            _atRetry = false;
            Grow(ref _atIndices, _atMix.IndexCount);
            byte[] flags = _atMix.VertexFlags();
            int used = 0;
            foreach (var d in _atMix.Draws)
            {
                var topology = d.LineList ? MeshTopology.Lines : MeshTopology.Triangles;
                if (d.Pass > PassAfterPost || d.VisibleVertices == 0 || IsFrameBuffer(d.Texture) || d.Texture == RwttTextureName) continue;
                var look = LookOf(d, _atMix.Blends);
                if (look.Mask == 0 || look.NeedsScreenCopy) continue;
                string textureKey = look.Textured ? d.Texture : "";
                if (look.Textured && (textureKey.Length == 0 || textureKey == "NoTexture")) continue;
                int first = used;
                used = AppendPrimitives(_atMix, d, _atIndices, used, flags, look.Textured);
                if (used == first) continue;
                var material = MaterialFor(textureKey, look, d.Pass == PassAfterPost, fetchUpdate, _atFetch);
                // a texture still being read: drawn once it is there
                if (!material) { used = first; _atRetry = true; continue; }
                int last = _atParts.Count - 1;
                if (last >= 0 && _atParts[last] is var p && p.Material == material && p.Pass == d.Pass && p.Topology == topology)
                    _atParts[last] = (material, d.Pass, p.First, used - p.First, topology);
                else _atParts.Add((material, d.Pass, first, used - first, topology));
            }
            if (used == 0) { _atParts.Clear(); return false; }
            return true;
        }

        private bool AtOneHasPass(int pass)
        {
            foreach (var p in _atParts) if (p.Pass == pass) return true;
            return false;
        }

        private void AtOneDrawPass(RasterCommandBuffer cmd, int pass)
        {
            for (int i = 0; i < _atParts.Count; i++)
                if (_atParts[i].Pass == pass) cmd.DrawMesh(_atMesh, Matrix4x4.identity, _atParts[i].Material, i, 0, _atProps);
        }

        /// <summary>Lane R10: a fall the falling-water look draws instead (never kept here).</summary>
        private bool FallTaken(string id, Draw d) => _fallsHidden && Looks.FallingWater.FallingWaterRules.Effect(id) && CanTakeFall(d, Capture.Blends);

        /// <summary>Whether Build leaves the draw of <paramref name="id"/> (<paramref name="d"/>) out: a listed or rule-classified flickering light while it plays on its own clock.</summary>
        private bool AtOneSkips(string id, in Draw d) => _atActive && IsAtOneDraw(id, Capture, d);

        /// <summary>Lane B331, for EditMode tests: whether Build leaves out a draw of <paramref name="id"/> with <paramref name="key"/> (no place: by its program alone).</summary>
        internal bool AtOneSkipsForTest(string id, ulong key) =>
            _atActive && (id != null ? IsAtOneEffect(id) : key != 0 && HeldByProgram((uint)key));

        /// <summary>Lane B423, for EditMode tests: whether Build leaves out draw <paramref name="index"/> of the capture (its owner as decoded).</summary>
        internal bool AtOneSkipsDrawForTest(int index) => AtOneSkips(_owners.IdAt(index, _level ?? ""), Capture.Draws[index]);

        /// <summary>Lane B331, for census and tests: whether effect <paramref name="id"/> is currently put at 1×.</summary>
        internal bool IsAtOneForCensus(string id) => AlwaysAtOne.On && IsAtOneEffect(id);

        /// <summary>Lane B331, for census and diagnostics: whether the runtime rule (not only the hand list) classified <paramref name="id"/>.</summary>
        internal bool IsFlickerRuleMatch(string id) => _flicker.IsFlickering(id);

        /// <summary>Lane B331, for EditMode tests: whether AlwaysAtOne is active at <paramref name="speed"/>.</summary>
        internal bool AtOneActiveForTest(double speed) => AlwaysAtOne.On && UpdateCursor.Steps(speed);

        /// <summary>Lane B261, for EditMode tests: feeds Capture into the real always-1x pipeline (GrowthHold + AtOneTake + Keep).</summary>
        internal void AtOneTakeForTest(string level, uint[] ownerWords, double ticks, Texture2D texture, uint[] ownerFlags = null,
            double? speed = null)
        {
            // lane B423: a speed given switches the 1x clock as AtOneFrame does (×1: off, above: on, a change resets the
            // playback); none keeps the old meaning (on while the setting is)
            bool active = speed.HasValue ? AlwaysAtOne.On && UpdateCursor.Steps(speed.Value) : AlwaysAtOne.On;
            if (speed.HasValue && active != _atActive) { _atActive = active; AtOneReset(); }
            _atActive = active;
            _level = level;
            int placeCount = ownerFlags != null ? ownerWords.Length : 0;
            int need = 4 + 4 * ownerWords.Length + 20 * placeCount;
            if (_owners.Bytes.Length < need) _owners.Bytes = new byte[need];
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(_owners.Bytes.AsSpan(0, 4), (uint)ownerWords.Length);
            for (int i = 0; i < ownerWords.Length; i++)
                System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(_owners.Bytes.AsSpan(4 + 4 * i, 4), ownerWords[i]);
            int at = 4 + 4 * ownerWords.Length;
            for (int i = 0; i < placeCount; i++)
            {
                System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(_owners.Bytes.AsSpan(at, 4), ownerWords[i]);
                Array.Clear(_owners.Bytes, at + 4, 12);
                System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(_owners.Bytes.AsSpan(at + 16, 4), ownerFlags[i]);
                at += 20;
            }
            _owners.Index(need, Capture.Draws.Count);
            if (texture != null)
            {
                for (int i = 0; i < Capture.Draws.Count; i++)
                {
                    string t = Capture.Draws[i].Texture;
                    if (!string.IsNullOrEmpty(t) && !IsFrameBuffer(t) && t != RwttTextureName && !_textures.ContainsKey(t))
                        _textures[t] = texture;
                }
            }
            Revision++;
            ApplyGrowthHold();
            EnsureDrawFiltersCaptured();
            FlickerObserve();
            AtOneTakeAt(ticks, _flicker.Changed);
        }

        /// <summary>Lane B261, for EditMode tests: builds the always-1x mesh at playhead <paramref name="headTicks"/> (CPU blend so AtOneMixForTest holds blended vertices).</summary>
        internal void AtOneDrawAtForTest(double headTicks)
        {
            _atHead.Head = headTicks;
            AtOneDraw(Capture.Update, forceCpu: true);
        }

        /// <summary>Lane B331, for EditMode tests: exercises the steady-state GPU-blend path at <paramref name="headTicks"/>.</summary>
        internal void AtOneDrawGpuAtForTest(double headTicks)
        {
            _atHead.Head = headTicks;
            AtOneDraw(Capture.Update, forceCpu: false);
        }

        /// <summary>Lane B383 review, for EditMode tests: runs <see cref="AppendBlend"/> into a fresh <see cref="AtOneMixForTest"/>.</summary>
        internal void AtOneAppendBlendForTest(Frame a, Frame b, float w, double span, float share)
        {
            _atMix.Clear();
            AppendBlend(a, b, w, span, share);
        }

        /// <summary>
        /// Lane B423, for the room check: what the always-1x clock holds now (effects the rule picked, remembered draw
        /// keys and programs) and the draws of the shown capture the game's clock draws although they belong to an
        /// always-1x effect's program (unowned at the update's end: a particle born and gone between two updates).
        /// </summary>
        // lane B423, for the room check: how often the 1x clock started again, and how often a capture with none of its
        // draws dropped it while it ran
        private int _atStarts, _atEmptyResets;
        internal (int Starts, int EmptyResets) AtOneRestartsForTest => (_atStarts, _atEmptyResets);

        internal (int Rule, int Places, int HeldPlaces, int Unowned, int UnownedHeldProgs, int AtGameSpeed) AtOneHoldForTest()
        {
            int held = 0;
            for (int i = 0; i < _placeCount; i++) if (IsAtOneEffect(_places[i].Id)) held++;
            int unowned = 0, ofHeld = 0, atGameSpeed = 0;
            for (int i = 0; i < Capture.Draws.Count; i++)
            {
                var d = Capture.Draws[i];
                if (d.Key == 0 || _owners.IdAt(i, _level ?? "") != null) continue;
                unowned++;
                // a held light's by place (the nearest effect drawing its program is held), as Build decides it; one
                // whose effect a Remastered look stands in for is that look's, not the 1x clock's
                bool replaced = false;
                string owner = FirstPoint(Capture, d, out var point) ? PlaceOwner((uint)d.Key, point, out replaced) : null;
                if (owner == null || replaced || !IsAtOneEffect(owner)) continue;
                ofHeld++;
                if (_atActive && !AtOneSkips(null, d)) atGameSpeed++;
            }
            return (_flicker.FlickeringCount, _placeCount, held, unowned, ofHeld, atGameSpeed);
        }

        internal int AtOneMeshUploadsForTest => _atMeshUploads;
        internal float AtOneBlendWeightForTest => _atBlendWeight;
        internal Mesh AtOneMeshForTest => _atMesh;
        internal Frame AtOneMixForTest => _atMix;
        internal int AtOnePartCountForTest => _atParts.Count;
    }
}
