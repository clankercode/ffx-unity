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
            smoke.NotePlacedContext(c.Camera, c.Gamma);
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
