// FFXU (lane B197 field-pyreflies): the Remastered pyreflies of every field room and cutscene. Each of the game's
// pyrefly cards (a field program's wisp and glow-core draws, FieldPyreflyArt) is followed 1:1 by one PyreSmoke placed
// pyrefly (its place, its light and its life), and only that card's draws are hidden: the program's other draws
// (genk01's pink orbs and starbursts, a model) stay the game's, and a card the tracker has no room for stays the
// game's too. The opening's three programs stay with OpeningPyreflies (lane B79). Classic and --pyreflies=classic
// draw the game's own cards.
#nullable enable
using System;
using System.Collections.Generic;
using FFXU.Runtime.Effects;
using FFXU.Runtime.Effects.Remaster;
using UnityEngine;

namespace FFXU.Runtime.Looks.Fire
{
    internal sealed class FieldPyreflies : EffectDrawFilter
    {
        /// <summary>The group of the placed flies (<see cref="PyreSmoke.ClearPlaced"/>): never the opening's or a death's.</summary>
        internal const int FieldGroup = 0x197;
        /// <summary>
        /// Flies at once. PyreSmoke has <see cref="PyreSmoke.MaxPlaced"/> placed flies; the opening (only in znkd06)
        /// takes at most <see cref="PyreflyCardTracker.MaxTracked"/>, so both fit in that room too.
        /// </summary>
        internal const int Capacity = PyreSmoke.MaxPlaced - PyreflyCardTracker.MaxTracked;
        /// <summary>Cards read from one capture.</summary>
        internal const int MaxCards = 256;
        /// <summary>How much trail a fly keeps, seconds (the opening's middle program's).</summary>
        internal const float History = 0.70f;

        /// <summary>
        /// Lane B428 (owner report 0218, Belgemine's farewell in lmyt01): a room whose pyreflies are one person's being
        /// sent gets companion flies, so the scene is denser and gathered low around her. Each tracked fly keeps its
        /// card 1:1 (its place, light and life); <see cref="Boost.Extra"/> companions follow it, lowered toward the floor
        /// (<see cref="Boost.Drop"/>: the share of the card's height kept) and drawn in toward the swarm's middle
        /// (<see cref="Boost.Pull"/>). Companions use the same placed pass (B210's cost per fly) and only the room's
        /// spare places: the tracked flies and the companions together never pass <see cref="Capacity"/>.
        /// </summary>
        internal readonly struct Boost
        {
            public readonly string Map;
            public readonly int Extra;
            public readonly float Drop, Pull, Spread;
            public Boost(string map, int extra, float drop, float pull, float spread) { Map = map; Extra = extra; Drop = drop; Pull = pull; Spread = spread; }
        }

        /// <summary>Remiem Temple's great hall: Belgemine's pyreflies (field programs fp5/fp8 seen live) are its only ones.</summary>
        internal static readonly Boost[] Boosts = { new("lmyt01", 3, 0.45f, 0.45f, 1.6f) };

        internal static int BoostIndex(string? map)
        {
            if (map == null) return -1;
            for (int i = 0; i < Boosts.Length; i++) if (string.Equals(Boosts[i].Map, map, StringComparison.Ordinal)) return i;
            return -1;
        }

        /// <summary>
        /// Where companion <paramref name="k"/> of a fly at <paramref name="fly"/> flies: lower (its height above
        /// <paramref name="floor"/> times <see cref="Boost.Drop"/>), drawn toward the swarm's <paramref name="centre"/>,
        /// on its own slow circle of <see cref="Boost.Spread"/> (seeded, so each companion keeps its own path).
        /// </summary>
        internal static Vector3 CompanionPlace(in Boost b, Vector3 fly, Vector3 centre, float floor, uint seed, int k, float age)
        {
            uint h = (seed + 0x9E3779B9u * (uint)(k + 1)) * 0x85EBCA6Bu;
            h ^= h >> 13;
            float phase = (h & 0xFFFF) / 65536f * Mathf.PI * 2f;
            float speed = 0.35f + ((h >> 16) & 0xFF) / 255f * 0.45f;
            float radius = b.Spread * (0.45f + ((h >> 24) & 0xFF) / 255f * 0.55f);
            float a = phase + age * speed;
            var p = Vector3.Lerp(fly, new Vector3(centre.x, fly.y, centre.z), b.Pull);
            p.y = floor + Mathf.Max(fly.y - floor, 0f) * b.Drop + Mathf.Sin(a * 1.3f) * radius * 0.35f;
            p.x += Mathf.Cos(a) * radius;
            p.z += Mathf.Sin(a) * radius;
            return p;
        }

        private int _boost = -1;
        private PyreSmoke.PlacedFlyHandle[] _companions = Array.Empty<PyreSmoke.PlacedFlyHandle>();
        // by tracker slot: the fly the slot's companions follow (a slot taken by a new card starts its own)
        private uint[] _companionOwner = Array.Empty<uint>();
        private int _companionCount;
        internal int CompanionCount => _companionCount;

        private readonly PyreSmoke? _explicitSmoke;
        private readonly Func<bool>? _cutProvider;
        private readonly PyreflyCardTracker _tracker;
        // a room's field programs, each with its index for the tracker (-1: not ours)
        private readonly Dictionary<string, int> _programs = new(64, StringComparer.Ordinal);
        // by program index: whether it has drawn the pyrefly wisp in this room. A glow core alone is not a pyrefly
        // (the shared 15456 sheet is also Bevelle's glyph glows and genk06's sphere): only a wisp program's cores are
        private bool[] _drewWisp = new bool[32];
        private bool _anyWisp;
        private string? _lastId;
        private int _lastIdx = -1;
        private string? _level, _map;
        private uint _lastCaptureUpdate, _lastCutUpdate;
        private bool _hasCaptureUpdate, _hasCutUpdate, _valid, _any;
        private EffectDrawView.Frame? _lastFrame;
        private int _lastDrawCount = -1, _lastDrawRevision = -1;
        private float _captureAlpha;
        private int _started, _skipped, _skippedShown;

        internal FieldPyreflies(PyreSmoke? smoke = null, Func<bool>? cutProvider = null)
        {
            _explicitSmoke = smoke;
            _cutProvider = cutProvider;
            _tracker = new PyreflyCardTracker(Capacity, MaxCards, evictWhenFull: false, ProgramOf, KindOf, 0x197u,
                allowUnkeyed: false, mayMatchTexture: MayMatchTexture);
        }

        private PyreSmoke? Smoke => _explicitSmoke ?? EffectReplacements.Find(EffectReplacements.DeathKey) as PyreSmoke;
        private bool IsCutNow() => _cutProvider != null ? _cutProvider() : GameHost.Instance?.View?.Cut == true;

        public override int Started => _started;
        public override int Showing => _tracker.ActiveCount;
        /// <summary>Cards seen in the last capture read.</summary>
        internal int LiveCardCount => _valid ? _tracker.ObservedCount : 0;
        internal int ActiveFlyCount => _tracker.ActiveCount;
        /// <summary>Cards of the last capture left to the game (no room in the tracker).</summary>
        internal int RefusedCards => _valid ? _tracker.Refused : 0;
        /// <summary>The game's draws hidden in the last capture built.</summary>
        internal int SkippedDraws => _skippedShown;
        /// <summary>The field programs of this room that draw pyrefly art, by index (for the checks).</summary>
        internal int ProgramCount => _programs.Count;

        public override string Describe() =>
            $"{ActiveFlyCount} field pyrefly(s) on {LiveCardCount} card(s), {RefusedCards} left to the game, "
            + $"{SkippedDraws} draw(s) hidden ({_started} spawned)";

        internal int CopyTrackedSnapshot(PyreflyCardTracker.TrackedSnapshot[] dst) => _tracker.CopyTrackedSnapshot(dst);
        /// <summary>The tracker itself (the dev probe's trace reads its slots).</summary>
        internal PyreflyCardTracker Tracker => _tracker;

        // ---- which draws are ours ---------------------------------------------------------------------------------

        private int ProgramOf(string? id)
        {
            if (id == null) return -1;
            if (ReferenceEquals(id, _lastId)) return _lastIdx;
            if (!_programs.TryGetValue(id, out int idx))
            {
                // a field program, not one a whole-effect replacement already stands in for (the opening's)
                idx = FieldPyreflyArt.IsFieldProgram(id) && !EffectReplacements.IsRegistered(id) ? _programs.Count : -1;
                _programs.Add(id, idx);
            }
            _lastId = id;
            _lastIdx = idx;
            return idx;
        }

        private bool MayMatchTexture(string? texture) => FieldPyreflyArt.Classify(_map, texture) != FieldPyreflyArt.Kind.Other;

        private PyreflyCardTracker.DrawKind KindOf(string? id, string? texture)
        {
            switch (FieldPyreflyArt.Classify(_map, texture))
            {
                case FieldPyreflyArt.Kind.Wisp: return PyreflyCardTracker.DrawKind.Trail;
                case FieldPyreflyArt.Kind.Core:
                    int idx = ProgramOf(id);
                    return idx >= 0 && idx < _drewWisp.Length && _drewWisp[idx]
                        ? PyreflyCardTracker.DrawKind.Head : PyreflyCardTracker.DrawKind.Other;
                default: return PyreflyCardTracker.DrawKind.Other;
            }
        }

        /// <summary>Notes the programs that draw the wisp in this capture (before its cards are read).</summary>
        private void NoteWispPrograms(EffectDrawView.Frame frame, Func<int, string?> idOf)
        {
            var draws = frame.Draws;
            for (int i = 0; i < draws.Count; i++)
            {
                var d = draws[i];
                if (d.Pass > EffectDrawView.PassDtt || d.VisibleVertices <= 0 || d.IndexCount < 6 || d.LineList) continue;
                // the texture first: most of a room's draws are not pyrefly art and need no id
                if (FieldPyreflyArt.Classify(_map, d.Texture) != FieldPyreflyArt.Kind.Wisp) continue;
                int idx = ProgramOf(idOf(i));
                if (idx < 0) continue;
                if (idx >= _drewWisp.Length) Array.Resize(ref _drewWisp, Math.Max(idx + 1, _drewWisp.Length * 2));
                _drewWisp[idx] = true;
                _anyWisp = true;
            }
        }

        /// <summary>For the checks: whether program <paramref name="id"/> has drawn the wisp in this room.</summary>
        internal bool DrewWisp(string? id)
        {
            int idx = ProgramOf(id);
            return idx >= 0 && idx < _drewWisp.Length && _drewWisp[idx];
        }

        /// <summary>For the checks: <see cref="SkipsDraw"/> without counting.</summary>
        internal bool SkipsDrawQuiet(int draw) => _valid && _tracker.DrawTracked(draw);

        /// <summary>Lane B331: read-only skip check for <see cref="EffectDrawView"/>'s AtOne priority check.</summary>
        public override bool IsDrawSkipped(int draw) => SkipsDrawQuiet(draw);

        public override bool SkipsDraw(int draw)
        {
            if (!_valid || !_tracker.DrawTracked(draw)) return false;
            _skipped++;
            return true;
        }

        // ---- the game's cards, a capture at a time ----------------------------------------------------------------

        public override void Capture(EffectDrawView.Frame frame, Func<int, string> idOf, string level)
        {
            _skippedShown = _skipped;
            _skipped = 0;
            var smoke = Smoke;
            EnterLevel(level, smoke);
            _valid = false;
            if (_map == null || smoke == null || !PyreSmoke.Available) return;
            var view = GameHost.Instance?.View;
            var draw = EffectsRuntime.Instance?.Draw;
            int rev = draw != null ? draw.Revision : -1;
            long probe = BenchProbe.Begin();
            Step(frame, idOf, frame.Update, view != null ? view.Alpha : 1f, IsCutNow(), smoke, rev);
            BenchProbe.End("fp.capture", probe);
            _valid = true;
        }

        /// <summary>A new room: its own programs and sheets, and no fly carried over.</summary>
        internal void EnterLevel(string? level, PyreSmoke? smoke)
        {
            if (string.Equals(level, _level, StringComparison.Ordinal)) return;
            ClearAll(smoke);
            _programs.Clear();
            Array.Clear(_drewWisp, 0, _drewWisp.Length);
            _anyWisp = false;
            _lastId = null;
            _lastIdx = -1;
            _level = level;
            _map = FieldPyreflyArt.MapCodeOf(level);
            _boost = BoostIndex(_map);
            if (_boost >= 0 && _companions.Length == 0) _companions = new PyreSmoke.PlacedFlyHandle[Capacity * Boosts[_boost].Extra];
        }

        /// <summary>Reads a capture's cards (once per update; a re-read of the same update re-maps draw indices without advancing motion).</summary>
        internal void Step(EffectDrawView.Frame frame, Func<int, string?> idOf, uint captureUpdate, float viewAlpha, bool cut,
            PyreSmoke smoke, int drawRevision = -1)
        {
            bool isNewCut = cut && (!_hasCutUpdate || captureUpdate != _lastCutUpdate);
            bool discontinuity = _hasCaptureUpdate && (captureUpdate < _lastCaptureUpdate || captureUpdate - _lastCaptureUpdate > 30u);
            bool hardCut = isNewCut || discontinuity;
            bool emptyRetry = _hasCaptureUpdate && captureUpdate == _lastCaptureUpdate
                && _lastDrawCount == 0 && frame.Draws.Count > 0 && _tracker.ActiveCount == 0;
            bool newCapture = !_hasCaptureUpdate || captureUpdate != _lastCaptureUpdate || hardCut || emptyRetry;
            if (!newCapture)
            {
                bool same = ReferenceEquals(frame, _lastFrame) && frame.Draws.Count == _lastDrawCount
                    && drawRevision >= 0 && drawRevision == _lastDrawRevision;
                if (same) { _valid = true; return; }
                _lastFrame = frame;
                _lastDrawCount = frame.Draws.Count;
                _lastDrawRevision = drawRevision;
                NoteWispPrograms(frame, idOf);
                if (!_anyWisp && _tracker.ActiveCount == 0) _tracker.ClearDraws();
                else _tracker.RemapDraws(frame, idOf);
                _valid = true;
                return;
            }
            _hasCaptureUpdate = true;
            _lastCaptureUpdate = captureUpdate;
            _lastFrame = frame;
            _lastDrawCount = frame.Draws.Count;
            _lastDrawRevision = drawRevision;
            if (hardCut)
            {
                if (cut) { _hasCutUpdate = true; _lastCutUpdate = captureUpdate; }
                if (_any) smoke.ClearPlaced(FieldGroup);
                _captureAlpha = 1f;
            }
            else _captureAlpha = Mathf.Clamp01(viewAlpha);
            NoteWispPrograms(frame, idOf);
            if (!_anyWisp && _tracker.ActiveCount == 0)
            {
                _tracker.ClearDraws();
                _valid = true;
                return;
            }
            _tracker.Ingest(frame, idOf, captureUpdate, hardCut);
            if (!hardCut)
                for (int i = 0; i < _tracker.RetiredCount; i++) smoke.ReleasePlaced(_tracker.RetiredHandle(i));
            _valid = true;
        }

        // ---- the Remastered flies, a frame at a time --------------------------------------------------------------

        public override void Tick(string id, in EffectContext c)
        {
            var smoke = Smoke;
            if (smoke == null || !PyreSmoke.Available) return;
            if (_tracker.ActiveCount == 0)
            {
                if (_companionCount > 0) ReleaseCompanions(smoke);
                if (_any && IsCutNow()) { smoke.ClearPlaced(FieldGroup); _any = false; }
                return;
            }
            var view = GameHost.Instance?.View;
            long probe = BenchProbe.Begin();
            Place(smoke, view != null ? view.Alpha : 1f, in c);
            BenchProbe.End("fp.place", probe);
        }

        /// <summary>Moves each fly between its card's last two places (the frame's share of the update).</summary>
        internal void Place(PyreSmoke smoke, float viewAlpha, in EffectContext c)
        {
            if (c.Dt > 0f)
            {
                float clamped = Mathf.Clamp01(viewAlpha);
                if (clamped > _captureAlpha) _captureAlpha = clamped;
            }
            float alpha = _captureAlpha;
            float dt = c.Dt;
            for (int i = 0; i < _tracker.Capacity; i++)
            {
                ref var t = ref _tracker.Slot(i);
                if (!t.Active) continue;
                // the smoke's own kill (the host's map change) drops every placed fly: start this one again
                if (t.Handle.IsValid && !smoke.IsPlacedLive(t.Handle)) t.Handle = default;
                bool spawned = t.Handle.IsValid;
                if (spawned && dt > 0f) t.Age += dt;
                Vector3 pos = t.HasPrev ? Vector3.Lerp(t.PrevPos, t.CurPos, alpha) : t.CurPos;
                float light = t.HasPrev ? Mathf.Lerp(t.PrevAlpha, t.CurAlpha, alpha) : t.CurAlpha;
                t.LastRenderPos = pos;
                t.LastRenderAlpha = light;
                float trailScale = Mathf.Clamp(t.HeadWidth * 1.9f, 1.0f, 5.5f);
                float driftScale = Mathf.Clamp(t.HeadWidth * 0.30f, 0.15f, 1.4f);
                if (!spawned)
                {
                    t.Handle = smoke.SpawnPlaced(pos, light, t.HeadWidth, t.Seed, trailScale: trailScale, driftScale: driftScale,
                        history: History, group: FieldGroup, hueOverride: t.Hue);
                    if (t.Handle.IsValid)
                    {
                        _started++;
                        _any = true;
                        if (t.JustSpawned && t.SpawnObservedIdx >= 0)
                        {
                            ref readonly var obs = ref _tracker.Observed(t.SpawnObservedIdx);
                            if (obs.SeedCount >= 2 && obs.Alpha > 0.15f)
                            {
                                float span = History * Mathf.Clamp01(obs.TrailQuadCount / 30f);
                                smoke.SeedPlacedTrail(t.Handle, _tracker.SeedBuffer, obs.SeedOffset, obs.SeedCount, light, span);
                                smoke.UpdatePlaced(t.Handle, pos, light, t.HeadWidth, 0f);
                            }
                        }
                    }
                }
                else smoke.UpdatePlaced(t.Handle, pos, light, t.HeadWidth, dt, resetTrail: false, trailScale: trailScale);
                t.JustSpawned = false;
                t.SpawnObservedIdx = -1;
            }
            if (_boost >= 0) PlaceCompanions(smoke, in Boosts[_boost], dt);
            smoke.NotePlacedContext(c.Camera, c.Gamma);
        }

        /// <summary>The last card gone: its companions go with it (they fade out as a released fly does).</summary>
        private void ReleaseCompanions(PyreSmoke smoke)
        {
            for (int i = 0; i < _companions.Length; i++)
                if (_companions[i].IsValid) { smoke.ReleasePlaced(_companions[i]); _companions[i] = default; }
            _companionCount = 0;
        }

        /// <summary>Lane B428: the boosted room's companions, after the tracked flies (their places this frame).</summary>
        private void PlaceCompanions(PyreSmoke smoke, in Boost b, float dt)
        {
            int extra = b.Extra;
            if (_companions.Length < _tracker.Capacity * extra) Array.Resize(ref _companions, _tracker.Capacity * extra);
            if (_companionOwner.Length < _tracker.Capacity) Array.Resize(ref _companionOwner, _tracker.Capacity);
            // the swarm's middle and floor: the live flies' mean, the lowest of them
            Vector3 sum = Vector3.zero;
            float floor = float.MaxValue;
            int live = 0;
            for (int i = 0; i < _tracker.Capacity; i++)
            {
                ref var t = ref _tracker.Slot(i);
                if (!t.Active || !t.Handle.IsValid) continue;
                sum += t.LastRenderPos;
                floor = Mathf.Min(floor, t.LastRenderPos.y);
                live++;
            }
            Vector3 centre = live > 0 ? sum / live : Vector3.zero;
            // the tracked flies first: companions only in the places left over
            int room = Math.Max(Capacity - _tracker.ActiveCount, 0);
            _companionCount = 0;
            for (int i = 0; i < _tracker.Capacity; i++)
            {
                ref var t = ref _tracker.Slot(i);
                bool on = t.Active && t.Handle.IsValid;
                bool newOwner = on && _companionOwner[i] != t.StableId;
                if (on) _companionOwner[i] = t.StableId;
                for (int k = 0; k < extra; k++)
                {
                    ref var h = ref _companions[i * extra + k];
                    if (newOwner && h.IsValid) { smoke.ReleasePlaced(h); h = default; }
                    if (!on || _companionCount >= room)
                    {
                        if (h.IsValid) { smoke.ReleasePlaced(h); h = default; }
                        continue;
                    }
                    if (h.IsValid && !smoke.IsPlacedLive(h)) h = default;
                    var pos = CompanionPlace(in b, t.LastRenderPos, centre, floor, t.Seed, k, t.Age);
                    float light = t.LastRenderAlpha * 0.85f;
                    float width = t.HeadWidth * 0.8f;
                    if (!h.IsValid)
                        h = smoke.SpawnPlaced(pos, light, width, t.Seed * 31u + (uint)k + 1u, trailScale: Mathf.Clamp(width * 1.9f, 1f, 5.5f),
                            driftScale: Mathf.Clamp(width * 0.30f, 0.15f, 1.4f), history: History, group: FieldGroup, hueOverride: t.Hue);
                    else smoke.UpdatePlaced(h, pos, light, width, dt, resetTrail: false);
                    if (h.IsValid) _companionCount++;
                }
            }
        }

        private void ClearAll(PyreSmoke? smoke)
        {
            _tracker.Clear();
            _hasCaptureUpdate = false;
            _hasCutUpdate = false;
            _lastFrame = null;
            _lastDrawCount = -1;
            _lastDrawRevision = -1;
            _captureAlpha = 0f;
            _valid = false;
            // the companions are in the field group too: cleared with it
            Array.Clear(_companions, 0, _companions.Length);
            Array.Clear(_companionOwner, 0, _companionOwner.Length);
            _companionCount = 0;
            if (_any) smoke?.ClearPlaced(FieldGroup);
            _any = false;
        }

        /// <summary>The setting switched off, or the master switch: the flies go, the game's cards come back.</summary>
        public override void Kill()
        {
            ClearAll(Smoke);
            _level = null;
            _map = null;
            // the cards are no longer stood in for: the shown capture must draw them again (also while paused)
            EffectsRuntime.Instance?.Draw?.RequestRebuild();
        }

        /// <summary>
        /// The host's map-change kill. The draw view builds the new room's capture before the remaster tick runs, so
        /// <see cref="EnterLevel"/> may already have moved to <paramref name="level"/>: then its flies are the new
        /// room's and stay (no one-frame pop of the game's cards). Otherwise the old room's go.
        /// </summary>
        public override void KillForLevel(string? level)
        {
            if (level != null && string.Equals(level, _level, StringComparison.Ordinal)) return;
            Kill();
        }
    }
}
