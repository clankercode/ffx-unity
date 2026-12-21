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

        /// <summary>
        /// Lane B584: a person in a cutscene: where the game stands them (their model's root, which the game's flies
        /// are placed round) and the world box of their drawn body (a cutscene often poses the body well away from it).
        /// </summary>
        internal readonly struct SceneBody
        {
            public readonly Vector3 Root;
            public readonly Bounds Box;
            public SceneBody(Vector3 root, Bounds box) { Root = root; Box = box; }
        }

        /// <summary>
        /// Lane B584: the drawn people of a cutscene, added to the list; false outside a cutscene (the player has
        /// control, a battle, a room change). Tests give their own.
        /// </summary>
        internal delegate bool SceneBodies(List<SceneBody> into);
        private readonly SceneBodies? _bodiesProvider;

        internal FieldPyreflies(PyreSmoke? smoke = null, Func<bool>? cutProvider = null, SceneBodies? bodies = null)
        {
            _explicitSmoke = smoke;
            _cutProvider = cutProvider;
            _bodiesProvider = bodies;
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
            + $"{SkippedDraws} draw(s) hidden ({_started} spawned); keepers {_keeperCount} ({_keeperWhy})";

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
                ReleaseKeepers(smoke);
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
            PlaceKeepers(smoke, c.Camera, dt);
            smoke.NotePlacedContext(c.Camera, c.Gamma);
        }

        // ---- lane B584: close-up keepers ---------------------------------------------------------------------------

        /// <summary>
        /// Lane B584 (owner report 2026-12-21, Auron's close-up in sins06's farewell): the game places a room's pyreflies
        /// round a person's body at their own height and reach, so a narrow close-up of that person (17.8 degrees,
        /// the face filling the frame) sees none of them: every fly is off the picture's edge, in both looks. In a
        /// cutscene, when the camera frames a body the room's swarm is gathered round and no tracked fly is in view,
        /// up to <see cref="MaxKeepers"/> keeper flies stay in the picture: each follows one tracked fly's own motion,
        /// shrunk (<see cref="CloseUpFrame"/>) round the framed part of the body, dimmer (<see cref="KeeperLight"/>).
        /// They use the room's spare places only, and go (fading as a released fly does) once a tracked fly is in view.
        /// </summary>
        internal const int MaxKeepers = 6;
        /// <summary>A keeper's light, as a share of the fly it follows.</summary>
        internal const float KeeperLight = 0.6f;
        /// <summary>The least height a body fills on the picture (a share of its height) for its shot to be a close-up.</summary>
        internal const float CloseUpShare = 0.5f;
        /// <summary>The keepers' reach round the framed point, as a share of the picture's half-height there.</summary>
        internal const float KeeperReach = 0.55f;
        /// <summary>
        /// Where the keepers sit in the framed body's depth: 0 its box's nearest point, 1 its farthest. The middle (review
        /// of B584): the keepers fly round the body, seen beside it and hidden where the body stands in front of them,
        /// never over the face (at 0.35 they sat on Auron's forehead and glasses in the sins06 stills).
        /// </summary>
        internal const float KeeperDepth = 0.5f;
        /// <summary>
        /// The widest a swarm may reach (from its middle), as a share of its person's drawn height, to count as gathered
        /// round that person (review of B584): a room's ambient flies spread over the whole room (Macalania, the Farplane,
        /// Guadosalam) are no one's, and a close-up of anyone there keeps none.
        /// </summary>
        internal const float GatherReach = 1f;
        /// <summary>A keeper's head at most this many pixels wide on a 540-pixel-high picture (PyreSmoke's measure).</summary>
        internal const float KeeperMaxHalfPx = 24f;

        private readonly PyreSmoke.PlacedFlyHandle[] _keepers = new PyreSmoke.PlacedFlyHandle[MaxKeepers];
        private readonly uint[] _keeperOwner = new uint[MaxKeepers];
        private readonly int[] _keeperSlot = new int[MaxKeepers];
        private readonly Vector3[] _keeperPos = new Vector3[MaxKeepers];
        private readonly float[] _keeperWidth = new float[MaxKeepers];
        private readonly List<SceneBody> _bodies = new(16);
        private bool _keeping;
        private int _keeperCount;
        /// <summary>Why the keepers are (not) shown this frame, for the dev probe's line (a constant string: no allocation).</summary>
        private string _keeperWhy = "none yet";
        internal int KeeperCount => _keeperCount;
        /// <summary>Tests: the live keepers' places and head widths this frame (<paramref name="pos"/> cleared first).</summary>
        internal void KeepersForTest(List<Vector3> pos, List<float> width)
        {
            pos.Clear();
            width.Clear();
            for (int k = 0; k < MaxKeepers; k++)
                if (_keepers[k].IsValid) { pos.Add(_keeperPos[k]); width.Add(_keeperWidth[k]); }
        }

        /// <summary>
        /// Lane B584: the picture's frame for the keepers. The swarm (<paramref name="swarmCentre"/>, reaching
        /// <paramref name="swarmRadius"/>) belongs to the person whose root it is gathered round (across the ground, at
        /// up to a body's height and the swarm's reach above it); the shot is a close-up of them when their drawn body
        /// fills at least <see cref="CloseUpShare"/> of the picture's height. Then <paramref name="anchor"/> is the upper
        /// part of that body on the picture (held inside its middle), at <see cref="KeeperDepth"/> of the body's depth
        /// (so the keepers are round the body, most in front of it, as the swarm is round the person), <paramref name="scale"/> shrinks the swarm's reach to <see cref="KeeperReach"/>
        /// of the picture's half-height there, and <paramref name="maxWidth"/> is the widest head that stays within
        /// <see cref="KeeperMaxHalfPx"/>. False: no such person or no close-up.
        /// </summary>
        internal static bool CloseUpFrame(Camera camera, List<SceneBody> bodies, Vector3 swarmCentre, float swarmRadius,
            out Vector3 anchor, out float scale, out float maxWidth)
        {
            anchor = default;
            scale = 0f;
            maxWidth = 0f;
            if (camera == null || bodies == null || bodies.Count == 0 || !(swarmRadius >= 0f) || !IsFinite(swarmCentre)) return false;
            float viewHeight = PyreSmoke.ViewHeight(camera);
            if (!(viewHeight > 0f) || float.IsInfinity(viewHeight)) return false;
            int best = -1;
            float bestAcross = float.MaxValue;
            for (int i = 0; i < bodies.Count; i++)
            {
                var b = bodies[i];
                if (!(swarmRadius <= GatherReach * b.Box.size.y)) continue;
                float across = new Vector2(swarmCentre.x - b.Root.x, swarmCentre.z - b.Root.z).magnitude;
                if (!(across <= swarmRadius + 0.5f)) continue;
                float rise = swarmCentre.y - b.Root.y;
                if (rise < -swarmRadius || rise > b.Box.size.y + swarmRadius) continue;
                if (across < bestAcross) { bestAcross = across; best = i; }
            }
            if (best < 0) return false;
            var box = bodies[best].Box;
            // the body on the picture: its box's corners in viewport space (in front of the camera only)
            float x0 = float.MaxValue, x1 = float.MinValue, y0 = float.MaxValue, y1 = float.MinValue, z0 = float.MaxValue, z1 = float.MinValue;
            for (int c = 0; c < 8; c++)
            {
                var corner = box.center + Vector3.Scale(box.extents, new Vector3((c & 1) == 0 ? -1 : 1, (c & 2) == 0 ? -1 : 1, (c & 4) == 0 ? -1 : 1));
                var v = camera.WorldToViewportPoint(corner);
                if (!(v.z > camera.nearClipPlane)) continue;
                x0 = Mathf.Min(x0, v.x); x1 = Mathf.Max(x1, v.x); y0 = Mathf.Min(y0, v.y); y1 = Mathf.Max(y1, v.y);
                z0 = Mathf.Min(z0, v.z); z1 = Mathf.Max(z1, v.z);
            }
            if (!(z1 > camera.nearClipPlane)) return false;
            float cy0 = Mathf.Clamp01(y0), cy1 = Mathf.Clamp01(y1), cx0 = Mathf.Clamp01(x0), cx1 = Mathf.Clamp01(x1);
            if (cx1 <= cx0 || cy1 - cy0 < CloseUpShare) return false;
            // the body box's middle (KeeperDepth): the keepers fly at and behind it (PlaceKeepers), so the body hides
            // those behind it and the rest show beside it. The swarm's own depth is often the back of the box (the game's
            // flies circle the root, which a posed body may stand far in front of), where every keeper would be hidden.
            float depth = Mathf.Max(Mathf.Lerp(z0, z1, KeeperDepth), 3f * camera.nearClipPlane);
            var at = new Vector3(Mathf.Clamp(0.5f * (cx0 + cx1), 0.3f, 0.7f), Mathf.Clamp(cy1 - 0.3f * (cy1 - cy0), 0.35f, 0.7f), depth);
            anchor = camera.ViewportToWorldPoint(at);
            float half = 0.5f * depth * viewHeight;
            scale = Mathf.Min(1f, KeeperReach * half / Mathf.Max(swarmRadius, 1e-3f));
            maxWidth = KeeperMaxHalfPx * depth * viewHeight / 540f;
            return IsFinite(anchor) && scale > 0f && maxWidth > 0f;
        }

        /// <summary>Lane B584: whether <paramref name="p"/> is on the picture, its edges grown by <paramref name="margin"/> (viewport units).</summary>
        internal static bool OnPicture(Camera camera, Vector3 p, float margin)
        {
            var v = camera.WorldToViewportPoint(p);
            return v.z > camera.nearClipPlane && v.x >= -margin && v.x <= 1f + margin && v.y >= -margin && v.y <= 1f + margin;
        }

        private static bool IsFinite(Vector3 v) => !float.IsNaN(v.x + v.y + v.z) && !float.IsInfinity(v.x + v.y + v.z);

        /// <summary>Lane B584: the keepers, after the tracked flies and their companions (their places this frame).</summary>
        private void PlaceKeepers(PyreSmoke smoke, Camera? camera, float dt)
        {
            if (camera == null) { ReleaseKeepers(smoke); _keeperWhy = "no camera"; return; }
            // the swarm: the live tracked flies' middle and reach; on or off the picture
            Vector3 sum = Vector3.zero;
            int live = 0;
            bool anyNear = false, anyWell = false;
            for (int i = 0; i < _tracker.Capacity; i++)
            {
                ref var t = ref _tracker.Slot(i);
                if (!t.Active || !t.Handle.IsValid) continue;
                sum += t.LastRenderPos;
                live++;
                if (!anyNear && OnPicture(camera, t.LastRenderPos, 0.05f)) anyNear = true;
                if (!anyWell && OnPicture(camera, t.LastRenderPos, -0.05f)) anyWell = true;
            }
            // on once no tracked fly is near the picture; off once one is well inside it (no flicker at its edge)
            if (live == 0 || anyWell || !_keeping && anyNear)
            { ReleaseKeepers(smoke); _keeperWhy = live == 0 ? "no live fly" : "a fly is on the picture"; return; }
            // only now (no tracked fly on the picture) ask for the scene's people: a cutscene's, none otherwise
            _bodies.Clear();
            bool cutscene = _bodiesProvider != null ? _bodiesProvider(_bodies) : RuntimeBodies(_bodies);
            if (!cutscene || _bodies.Count == 0)
            { ReleaseKeepers(smoke); _keeperWhy = !cutscene ? "not a cutscene" : "no drawn person"; return; }
            Vector3 centre = sum / live;
            float reach = 0f;
            for (int i = 0; i < _tracker.Capacity; i++)
            {
                ref var t = ref _tracker.Slot(i);
                if (t.Active && t.Handle.IsValid) reach = Mathf.Max(reach, (t.LastRenderPos - centre).magnitude);
            }
            if (!CloseUpFrame(camera, _bodies, centre, reach, out var anchor, out float scale, out float maxWidth))
            { ReleaseKeepers(smoke); _keeperWhy = "not a close-up of the swarm's person"; return; }
            _keeping = true;
            _keeperWhy = "close-up";
            var forward = camera.transform.forward;
            float anchorDepth = Mathf.Max(Vector3.Dot(anchor - camera.transform.position, forward), 1e-3f);
            int room = Math.Max(Capacity - _tracker.ActiveCount - _companionCount, 0);
            int k = 0;
            _keeperCount = 0;
            for (int i = 0; i < _tracker.Capacity && k < MaxKeepers; i++)
            {
                ref var t = ref _tracker.Slot(i);
                if (!t.Active || !t.Handle.IsValid) continue;
                ref var h = ref _keepers[k];
                if (h.IsValid && (_keeperSlot[k] != i || _keeperOwner[k] != t.StableId)) { smoke.ReleasePlaced(h); h = default; }
                if (h.IsValid && !smoke.IsPlacedLive(h)) h = default;
                if (_keeperCount >= room)
                {
                    if (h.IsValid) { smoke.ReleasePlaced(h); h = default; }
                    k++;
                    continue;
                }
                _keeperSlot[k] = i;
                _keeperOwner[k] = t.StableId;
                // the fly's own swirl, shrunk, but never nearer the camera than the body's middle depth (KeeperDepth): the
                // body hides the keepers behind it, the rest show beside it, and none comes over the face
                var offset = t.LastRenderPos - centre;
                float toward = Vector3.Dot(offset, forward);
                if (toward < 0f) offset -= forward * toward;
                var pos = anchor + offset * scale;
                float light = t.LastRenderAlpha * KeeperLight;
                // no wider than KeeperMaxHalfPx at its own depth (maxWidth is the anchor's)
                float kDepth = Vector3.Dot(pos - camera.transform.position, forward);
                float width = Mathf.Min(t.HeadWidth, maxWidth * Mathf.Clamp(kDepth / anchorDepth, 0f, 1f));
                if (!h.IsValid)
                    h = smoke.SpawnPlaced(pos, light, width, t.Seed * 131u + (uint)k + 7u, trailScale: Mathf.Clamp(width * 1.9f, 0.4f, 5.5f),
                        driftScale: Mathf.Clamp(width * 0.30f, 0.05f, 1.4f), history: History, group: FieldGroup, hueOverride: t.Hue);
                else smoke.UpdatePlaced(h, pos, light, width, dt, resetTrail: false);
                if (h.IsValid) { _keeperCount++; _any = true; _keeperPos[k] = pos; _keeperWidth[k] = width; }
                k++;
            }
            for (; k < MaxKeepers; k++)
                if (_keepers[k].IsValid) { smoke.ReleasePlaced(_keepers[k]); _keepers[k] = default; }
        }

        private void ReleaseKeepers(PyreSmoke smoke)
        {
            _keeping = false;
            if (_keeperCount == 0) return;
            for (int k = 0; k < MaxKeepers; k++)
                if (_keepers[k].IsValid) { smoke.ReleasePlaced(_keepers[k]); _keepers[k] = default; }
            _keeperCount = 0;
        }

        /// <summary>
        /// Lane B584: the game's people in a cutscene (no control, no battle, no room change): each drawn party member's
        /// or NPC's shown model, its root and its body's world box. False outside a cutscene.
        /// </summary>
        private static bool RuntimeBodies(List<SceneBody> into)
        {
            var view = GameHost.Instance?.View;
            var s = view?.Current;
            var world = StateView3D.Instance;
            if (view == null || s == null || world == null) return false;
            if (s.World.PlayerControl || s.World.Battle || s.World.MapChange) return false;
            foreach (var f in view.Actors())
            {
                if (!f.Shown) continue;
                var a = f.Actor;
                if (a.Kind != 0 && a.Kind != 2) continue;
                var model = world.ActorModel(a.Slot);
                if (model == null || !model.Root.activeInHierarchy) continue;
                if (UI.Battle.BattlePortraits.BodyBounds(model.Parts, out var box)) into.Add(new SceneBody(model.Root.transform.position, box));
            }
            return true;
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
            Array.Clear(_keepers, 0, _keepers.Length);
            _keeperCount = 0;
            _keeping = false;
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
