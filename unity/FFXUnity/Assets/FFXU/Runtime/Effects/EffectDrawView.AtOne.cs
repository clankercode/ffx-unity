// FFXU (lane B43, always-1x): the always-1x list's effects drawn at the game's normal rate whatever its speed.
using System;
using System.Collections.Generic;
using UnityEngine;

namespace FFXU.Runtime.Effects
{
    /// <summary>
    /// Lane B43: the clock of an always-1x effect above 1×. The game hands over one state of an effect each update, and
    /// above 1× an update folds several game ticks (about 3 at ×2 and 9 at ×4: lane B27), so the states in between never
    /// exist. FFXU moves from the state shown (A) to a later one (B) over B's distance in ticks at 30 ticks a wall second
    /// (at most <see cref="MostSpan"/>), then takes the newest state the game has as the next B and drops the ones it
    /// passed over. So the effect advances 30 game ticks a second, as at 1×, with no drift behind the game. Held (paused,
    /// a menu), it stands still.
    /// </summary>
    internal struct AtOneClock
    {
        /// <summary>The most ticks one move spans: the most the host folds into an update (<c>Sg_FrameSync</c>, 0.3 s).</summary>
        internal const double MostSpan = 9;
        internal const double TicksASecond = 30;

        /// <summary>The game ticks of the states moved from (A) and to (B), and how far between them (0..1).</summary>
        internal double From, To, Phase;
        internal bool Running;
        /// <summary>The game ticks the effect has advanced by, in all (the self-check's measure).</summary>
        internal double Advanced;
        // ticks of this frame not spent yet (the part after B was reached, for the next move)
        private double _left;

        /// <summary>A move's length in ticks: B's distance from A, 1 to <see cref="MostSpan"/>.</summary>
        internal double Span => Math.Min(Math.Max(To - From, 1), MostSpan);

        /// <summary>Starts at a state (A and B the same, B reached).</summary>
        internal void Start(double ticks) { From = To = ticks; Phase = 1; Running = true; _left = 0; }

        internal void Stop() { Running = false; Phase = 1; _left = 0; }

        /// <summary>
        /// A drawn frame <paramref name="dt"/> wall seconds after the last: the move goes on by 30 ticks a second.
        /// <paramref name="newest"/> is the ticks of the newest state the game has (NaN: none). True when B is reached and
        /// a newer state is there: the caller takes it as B and calls <see cref="Took"/>. With none newer, it waits at B.
        /// </summary>
        internal bool Advance(double dt, bool held, double newest)
        {
            _left = 0;
            if (!Running || held || dt <= 0) return false;
            double ticks = dt * TicksASecond, span = Span, rest = (1 - Phase) * span;
            if (ticks < rest) { Phase += ticks / span; Advanced += ticks; return false; }
            Advanced += rest; Phase = 1;
            if (double.IsNaN(newest) || newest <= To) return false;
            _left = ticks - rest;
            return true;
        }

        /// <summary>The newest state (its ticks <paramref name="newest"/>) is B now: the move to it starts from the old B
        /// with what was left of this frame. The states in between are never shown.</summary>
        internal void Took(double newest)
        {
            From = To; To = newest; Phase = 0;
            double span = Span, move = Math.Min(_left, span);
            Phase = move / span; Advanced += move; _left = 0;
        }

        /// <summary>Where between A and B the effect is drawn (1: B as it is).</summary>
        internal float Weight => (float)Math.Min(Math.Max(Phase, 0), 1);
    }

    public sealed partial class EffectDrawView
    {
        // A, B and the newest state of the listed draws, each a frame of its own; the one drawn (A to B)
        private Frame _atFrom = new(), _atTo = new(), _atNewest = new(), _atMix = new();
        private double _atFromTicks, _atToTicks, _atNewestTicks = double.NaN;
        private uint _atNewestUpdate, _atToUpdate;
        private AtOneClock _atClock;
        private bool _atActive;
        private readonly Mesh _atMesh = new Mesh { name = "FFX FXDR always 1x" };
        private int[] _atIndices = new int[1024];
        private readonly List<(Material Material, int Pass, int First, int Count, MeshTopology Topology)> _atParts = new(32);
        private float _atDrawnWeight = -1;
        // the game ticks of the last snapshots, by update (a capture is of one of them)
        private readonly (uint Update, double Ticks)[] _ticks = new (uint, double)[16];
        private int _ticksNext;
        private double _lastShownTicks = double.NaN;
        private readonly Dictionary<(ulong, int), int> _atAt = new();
        private readonly Dictionary<ulong, int> _atNth = new(), _atNthFrom = new();
        private TextureFetcher _atFetch;
        private bool _atRetry;

        /// <summary>For the checks: the game ticks the listed effects have advanced by (30 a wall second whatever the speed), and the update of the state they show.</summary>
        internal double AtOneTicks => _atActive ? _atClock.Advanced : _atBypassTicks;
        private double _atBypassTicks;
        internal long AtOneSource { get; private set; }
        /// <summary>Whether the listed effects are drawn on their own clock now (above 1×, the setting on).</summary>
        internal bool AtOneActive => _atActive;

        /// <summary>The always-1x list's draws shown this frame, and a sum over their vertices (the check's measure).</summary>
        internal (int Draws, double Sum) AtOneShown()
        {
            var f = _atActive ? _atMix : Capture;
            int draws = 0;
            double sum = 0;
            for (int i = 0; i < f.Draws.Count; i++)
            {
                if (!_atActive && !AlwaysAtOne.Effect(_owners.IdAt(i, _level ?? ""))) continue;
                var d = f.Draws[i];
                draws++;
                for (int k = d.First; k < d.First + d.Vertices; k++) sum += f.Colours[k].a + f.Colours[k].r + f.Positions[k].y * .001;
            }
            return (draws, sum);
        }

        private double TicksOf(uint update, Api.Snapshot state)
        {
            foreach (var (u, t) in _ticks) if (u == update && t > 0) return t;
            return state.GameTime * AtOneClock.TicksASecond;
        }

        /// <summary>
        /// Lane B43, once a drawn frame at the start of <see cref="Tick"/>: whether the listed effects run on their own
        /// clock (above 1×, <see cref="AlwaysAtOne.On"/>), and that clock's step. A change of either way rebuilds the capture
        /// (its listed draws are left out while active, drawn as the game has them otherwise).
        /// </summary>
        private void AtOneFrame(Api.Snapshot state, double speed, bool levelChanged, bool held)
        {
            if (_ticks[(_ticksNext + _ticks.Length - 1) % _ticks.Length].Update != state.Update)
            {
                _ticks[_ticksNext] = (state.Update, state.GameTime * AtOneClock.TicksASecond);
                _ticksNext = (_ticksNext + 1) % _ticks.Length;
            }
            bool active = AlwaysAtOne.On && UpdateCursor.Steps(speed);
            if (levelChanged || active != _atActive)
            {
                if (active != _atActive) _pending = true;
                _atActive = active;
                AtOneReset();
            }
            if (!_atActive)
            {
                // at 1× the listed effects are the game's own: their clock is the captures'
                AtOneSource = Capture.Update;
                double t = TicksOf(Capture.Update, state);
                if (!double.IsNaN(_lastShownTicks) && t > _lastShownTicks && t - _lastShownTicks <= 2 * AtOneClock.MostSpan)
                    _atBypassTicks += t - _lastShownTicks;
                _lastShownTicks = t;
                return;
            }
            if (_atClock.Advance(Time.unscaledDeltaTime, held, _atNewest.Draws.Count > 0 ? _atNewestTicks : double.NaN))
            {
                (_atFrom, _atTo, _atNewest) = (_atTo, _atNewest, _atFrom);
                _atFromTicks = _atToTicks; _atToTicks = _atNewestTicks; _atToUpdate = _atNewestUpdate;
                _atNewest.Clear(); _atNewestTicks = double.NaN;
                _atClock.Took(_atToTicks);
                _atDrawnWeight = -1;
            }
            AtOneSource = _atToUpdate;
            AtOneDraw(Capture.Update);
        }

        private void AtOneReset()
        {
            _atFrom.Clear(); _atTo.Clear(); _atNewest.Clear(); _atMix.Clear();
            _atNewestTicks = double.NaN; _atClock.Stop(); _atParts.Clear(); _atDrawnWeight = -1;
            _lastShownTicks = double.NaN;
        }

        /// <summary>
        /// A new capture while active: its listed draws become the newest state. None (the effect stopped, or a script
        /// took it away): nothing listed is drawn from now on, as the game has it. The first after none starts the clock.
        /// </summary>
        private void AtOneTake(Api.Snapshot state)
        {
            if (!_atActive) return;
            _atNewest.Clear();
            for (int i = 0; i < Capture.Draws.Count; i++)
                if (AlwaysAtOne.Effect(_owners.IdAt(i, _level))) CopyDraw(Capture, Capture.Draws[i], _atNewest);
            _atNewestUpdate = Capture.Update;
            _atNewestTicks = TicksOf(Capture.Update, state);
            if (_atNewest.Draws.Count == 0)
            {
                // the game shows none: neither does FFXU
                _atFrom.Clear(); _atTo.Clear(); _atClock.Stop(); _atParts.Clear(); _atDrawnWeight = -1;
            }
            else if (!_atClock.Running || _atTo.Draws.Count == 0)
            {
                (_atTo, _atNewest) = (_atNewest, _atTo);
                CopyFrame(_atTo, _atFrom);
                _atFromTicks = _atToTicks = _atNewestTicks; _atToUpdate = _atNewestUpdate;
                _atNewest.Clear(); _atNewestTicks = double.NaN;
                _atClock.Start(_atToTicks);
                _atDrawnWeight = -1;
            }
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
        /// The listed draws as drawn now: B's, each vertex of a draw that matches one of A's (the same key, its n-th, the
        /// same vertex count and texture) moved from A's place and colour by the clock's weight; a vertex that jumped
        /// further than the warp limit is drawn where B has it. Uploaded to its own mesh when the weight or B changed.
        /// </summary>
        private void AtOneDraw(uint fetchUpdate)
        {
            if (!_atClock.Running || _atTo.Draws.Count == 0) { _atParts.Clear(); return; }
            float w = _atClock.Weight;
            if (w == _atDrawnWeight && _atParts.Count > 0 && !_atRetry) return;
            _atDrawnWeight = w; _atRetry = false;
            CopyFrame(_atTo, _atMix);
            _atAt.Clear(); _atNth.Clear();
            var nthFrom = _atNthFrom;
            nthFrom.Clear();
            for (int i = 0; i < _atFrom.Draws.Count; i++)
            {
                var a = _atFrom.Draws[i];
                nthFrom.TryGetValue(a.Key, out int n); nthFrom[a.Key] = n + 1;
                _atAt[(a.Key, n)] = i;
            }
            // lane B36's rule (EffectBlend.Starts): the warp limit times the ticks the move spans, checked a particle
            // (a quad of a batch, EffectBlend.Group) at a time, so a particle born, killed or matched to another one
            // between A and B is drawn where B has it, never smeared across the jump, and a quad never tears
            float warp2 = WarpDistance * (float)_atClock.Span;
            warp2 *= warp2;
            for (int i = 0; i < _atMix.Draws.Count; i++)
            {
                var d = _atMix.Draws[i];
                _atNth.TryGetValue(d.Key, out int n); _atNth[d.Key] = n + 1;
                if (w >= 1 || d.Key == 0 || !_atAt.TryGetValue((d.Key, n), out int j)) continue;
                var a = _atFrom.Draws[j];
                if (a.Vertices != d.Vertices || a.Texture != d.Texture) continue;
                int group = EffectBlend.Group(d.Vertices);
                for (int g = 0; g + group <= d.Vertices; g += group)
                {
                    bool jumped = false;
                    for (int k = g; k < g + group && !jumped; k++)
                    {
                        var p = _atFrom.Positions[a.First + k];
                        jumped = Blendable(p, _atFrom.Colours[a.First + k]) && (_atMix.Positions[d.First + k] - p).sqrMagnitude > warp2;
                    }
                    if (jumped) continue;
                    for (int k = g; k < g + group; k++)
                    {
                        var p = _atFrom.Positions[a.First + k];
                        var c = _atFrom.Colours[a.First + k];
                        if (!Blendable(p, c)) continue;
                        _atMix.Positions[d.First + k] = Vector3.LerpUnclamped(p, _atMix.Positions[d.First + k], w);
                        _atMix.Colours[d.First + k] = Color.LerpUnclamped(c, _atMix.Colours[d.First + k], w);
                    }
                }
            }
            _atParts.Clear();
            Grow(ref _atIndices, _atMix.IndexCount);
            int used = 0;
            foreach (var d in _atMix.Draws)
            {
                var topology = d.LineList ? MeshTopology.Lines : MeshTopology.Triangles;
                if (d.Pass > PassAfterPost || d.Vertices == 0 || d.Texture == FrameBufferName) continue;
                var look = LookOf(d, _atMix.Blends);
                if (look.Mask == 0) continue;
                string textureKey = look.Textured ? d.Texture : "";
                if (look.Textured && (textureKey.Length == 0 || textureKey == "NoTexture")) continue;
                int first = used;
                used = AppendPrimitives(_atMix, d, _atIndices, used);
                if (used == first) continue;
                var material = MaterialFor(textureKey, look, d.Pass == PassAfterPost, fetchUpdate, _atFetch);
                // a texture still being read: built again next frame
                if (!material) { used = first; _atRetry = true; continue; }
                int last = _atParts.Count - 1;
                if (last >= 0 && _atParts[last] is var p && p.Material == material && p.Pass == d.Pass && p.Topology == topology)
                    _atParts[last] = (material, d.Pass, p.First, used - p.First, topology);
                else _atParts.Add((material, d.Pass, first, used - first, topology));
            }
            if (used == 0) { _atParts.Clear(); return; }
            Sanitise(_atMix.Positions, _atMix.VertexCount);
            Upload(_atMesh, _atMix.Positions, _atMix.Colours, _atMix.Uvs, _atMix.VertexCount, _atIndices, _atParts);
        }

        private bool AtOneHasPass(int pass)
        {
            foreach (var p in _atParts) if (p.Pass == pass) return true;
            return false;
        }

        private void AtOneDrawPass(UnityEngine.Rendering.RasterCommandBuffer cmd, int pass)
        {
            for (int i = 0; i < _atParts.Count; i++)
                if (_atParts[i].Pass == pass) cmd.DrawMesh(_atMesh, Matrix4x4.identity, _atParts[i].Material, i);
        }

        /// <summary>Whether Build leaves draw <paramref name="id"/> out: a listed effect while it runs on its own clock.</summary>
        private bool AtOneSkips(string id) => _atActive && AlwaysAtOne.Effect(id);
    }
}
