// FFXU (lane intro-pyreflies): replaces the opening campfire scene's (map 0x15d / 0x84, znkd06) pyrefly cards
// 1:1 with individually placed PyreSmoke pyreflies (Runtime/Effects/Remaster/PyreSmoke.cs) in Remastered.
// Classic and --pyreflies=classic keep the game's own cards.
#nullable enable
using System;
using FFXU.Runtime.Effects;
using FFXU.Runtime.Effects.Remaster;
using UnityEngine;

namespace FFXU.Runtime.Looks.Fire
{
    internal sealed class OpeningPyreflies : EffectReplacement
    {
        /// <summary>Group identifier passed to <see cref="PyreSmoke.ClearPlaced"/> so opening cleanup never disturbs death bursts.</summary>
        internal const int OpeningGroup = 0x15D;

        /// <summary>The znkd06 field programs that draw the opening's pyrefly cards (14496 heads + 14592 trails).</summary>
        internal static readonly string[] Keys =
        {
            "znkd06-fp5",  // foreground pyreflies rising beside the party and weapons hill
            "znkd06-fp6",  // rear-left high ruins pyreflies
            "znkd06-fp17", // mid-right ruins pyreflies
        };

        private readonly PyreSmoke? _explicitSmoke;
        private readonly Func<bool>? _cutProvider;
        private readonly PyreflyCardTracker _tracker = new PyreflyCardTracker();
        private readonly bool[] _programActive = new bool[Keys.Length];
        private EffectDrawView? _cachedDraw;
        private Func<int, string?>? _cachedIdOf;
        private uint _lastCaptureUpdate;
        private uint _lastCutUpdate;
        private bool _hasCaptureUpdate;
        private bool _hasCutUpdate;
        private float _captureAlpha;
        private int _started;

        internal OpeningPyreflies(PyreSmoke? smoke = null, Func<bool>? cutProvider = null)
        {
            _explicitSmoke = smoke;
            _cutProvider = cutProvider;
        }

        private bool IsCutNow() => _cutProvider != null ? _cutProvider() : GameHost.Instance?.View?.Cut == true;

        private PyreSmoke? Smoke => _explicitSmoke ?? EffectReplacements.Find(EffectReplacements.DeathKey) as PyreSmoke;

        public override int Started => _started;
        public override int Showing => _tracker.ActiveCount;
        internal int LiveCardCount => _tracker.ObservedCount;
        internal int ActiveFlyCount => _tracker.ActiveCount;

        public override string Describe() =>
            $"{ActiveFlyCount} opening pyrefly(s) on {LiveCardCount} live card(s) feeding PyreSmoke ({_started} spawned)";

        internal int CopyTrackedSnapshot(PyreflyCardTracker.TrackedSnapshot[] dst) => _tracker.CopyTrackedSnapshot(dst);
        internal int CopyObservedCards(PyreflyCardTracker.ObservedCard[] dst) => _tracker.CopyObservedCards(dst);

        internal static void Register(OpeningPyreflies handler)
        {
            for (int i = 0; i < Keys.Length; i++)
                EffectReplacements.Register(Keys[i], handler, RemasterRuntime.PyrefliesSetting);
        }

        internal static void Unregister()
        {
            for (int i = 0; i < Keys.Length; i++)
                EffectReplacements.Unregister(Keys[i]);
        }

        private bool AnyProgramActive()
        {
            for (int i = 0; i < _programActive.Length; i++)
                if (_programActive[i]) return true;
            return false;
        }

        private int FirstActiveProgram()
        {
            for (int i = 0; i < _programActive.Length; i++)
                if (_programActive[i]) return i;
            return -1;
        }

        public override void OnStart(string id, in EffectContext c)
        {
            int idx = PyreflyCardTracker.IndexOfProgram(id);
            if (idx < 0) return;
            _programActive[idx] = true;
        }

        public override void OnStop(string id, in EffectContext c)
        {
            int idx = PyreflyCardTracker.IndexOfProgram(id);
            if (idx < 0) return;
            _programActive[idx] = false;
            if (!AnyProgramActive())
            {
                var smoke = Smoke;
                if (IsCutNow()) ClearAll(smoke);
                else ReleaseAll(smoke);
            }
        }

        public override void Tick(string id, in EffectContext c)
        {
            // If all programs already stopped and a camera cut occurs while trails are fading, clear immediately.
            if (id == null)
            {
                if (!AnyProgramActive() && IsCutNow())
                    ClearAll(Smoke);
                return;
            }
            int idx = PyreflyCardTracker.IndexOfProgram(id);
            if (idx < 0) return;
            _programActive[idx] = true;
            if (FirstActiveProgram() != idx) return;

            var draw = EffectsRuntime.Instance?.Draw;
            if (draw == null) return;
            if (!ReferenceEquals(draw, _cachedDraw))
            {
                _cachedDraw = draw;
                _cachedIdOf = draw.IdOf;
            }
            var view = GameHost.Instance?.View;
            float viewAlpha = view != null ? view.Alpha : 1f;
            bool cut = view != null && view.Cut;
            StepWithCapture(draw.Capture, _cachedIdOf!, draw.Capture.Update, viewAlpha, cut, in c);
        }

        internal void StepWithCapture(
            EffectDrawView.Frame frame,
            Func<int, string?> idOf,
            uint captureUpdate,
            float viewAlpha,
            bool cut,
            in EffectContext c)
        {
            var smoke = Smoke;
            if (smoke == null || !PyreSmoke.Available) return;

            bool isNewCut = cut && (!_hasCutUpdate || captureUpdate != _lastCutUpdate);
            bool discontinuity = _hasCaptureUpdate && (captureUpdate < _lastCaptureUpdate || captureUpdate - _lastCaptureUpdate > 30u);
            bool hardCut = isNewCut || discontinuity;
            bool newCapture = !_hasCaptureUpdate || captureUpdate != _lastCaptureUpdate || hardCut;
            if (newCapture)
            {
                _hasCaptureUpdate = true;
                _lastCaptureUpdate = captureUpdate;
                if (hardCut)
                {
                    if (cut) { _hasCutUpdate = true; _lastCutUpdate = captureUpdate; }
                    smoke.ClearPlaced(OpeningGroup);
                    _captureAlpha = 1f;
                }
                else
                {
                    _captureAlpha = Mathf.Clamp01(viewAlpha);
                }

                _tracker.Ingest(frame, idOf, captureUpdate, hardCut);

                if (!hardCut)
                {
                    for (int i = 0; i < _tracker.RetiredCount; i++)
                        smoke.ReleasePlaced(_tracker.RetiredHandle(i));
                }
            }
            else if (c.Dt > 0f)
            {
                float clamped = Mathf.Clamp01(viewAlpha);
                if (clamped > _captureAlpha) _captureAlpha = clamped;
            }

            float alpha = _captureAlpha;
            float dt = c.Dt;

            for (int i = 0; i < PyreflyCardTracker.MaxTracked; i++)
            {
                ref var t = ref _tracker.Slot(i);
                if (!t.Active) continue;

                bool alreadySpawned = t.Handle.IsValid;
                if (alreadySpawned && dt > 0f) t.Age += dt;

                Vector3 basePos = t.HasPrev ? Vector3.Lerp(t.PrevPos, t.CurPos, alpha) : t.CurPos;
                float light = t.HasPrev ? Mathf.Lerp(t.PrevAlpha, t.CurAlpha, alpha) : t.CurAlpha;
                Vector3 renderPos = basePos + ComputeWander(in t, light);
                t.LastRenderPos = renderPos;
                t.LastRenderAlpha = light;

                float history = HistoryForProgram(t.ProgIdx);
                float trailScale = Mathf.Clamp(t.HeadWidth * 1.9f, 1.0f, 5.5f);
                float driftScale = Mathf.Clamp(t.HeadWidth * 0.30f, 0.15f, 1.4f);
                float heroBoost = t.ProgIdx == 0 && t.HasHeroFlare ? 1.25f : 1.0f;

                if (!alreadySpawned)
                {
                    t.Handle = smoke.SpawnPlaced(
                        renderPos, light, t.HeadWidth, t.Seed,
                        trailScale: trailScale,
                        driftScale: driftScale,
                        history: history,
                        group: OpeningGroup,
                        hueOverride: t.Hue,
                        heroBoost: heroBoost);
                    if (t.Handle.IsValid)
                    {
                        _started++;
                        if (t.JustSpawned && t.SpawnObservedIdx >= 0)
                        {
                            ref readonly var obs = ref _tracker.Observed(t.SpawnObservedIdx);
                            if (obs.SeedCount >= 2 && obs.Alpha > 0.15f)
                            {
                                float span = history * Mathf.Clamp01(obs.TrailQuadCount / 30f);
                                smoke.SeedPlacedTrail(t.Handle, _tracker.SeedBuffer, obs.SeedOffset, obs.SeedCount, light, span);
                                smoke.UpdatePlaced(t.Handle, renderPos, light, t.HeadWidth, 0f);
                            }
                        }
                    }
                }
                else
                {
                    smoke.UpdatePlaced(
                        t.Handle, renderPos, light, t.HeadWidth, dt,
                        resetTrail: false,
                        trailScale: trailScale,
                        heroBoost: heroBoost);
                }

                t.JustSpawned = false;
                t.SpawnObservedIdx = -1;
            }

            smoke.NotePlacedContext(c.Camera, c.Gamma);
        }

        internal static float HistoryForProgram(int progIdx) =>
            progIdx == 0 ? 0.85f : progIdx == 1 ? 0.50f : 0.70f;

        private static Vector3 ComputeWander(in PyreflyCardTracker.TrackedFly t, float light)
        {
            if (t.Age <= 0f || light <= 0.002f) return Vector3.zero;
            float amp = Mathf.Min(0.18f, t.HeadWidth * 0.12f) * Mathf.Clamp01(t.Age / 0.5f) * light;
            if (amp <= 1e-5f) return Vector3.zero;
            float px = PyreFlight.Rand(t.Seed, 0, 31) * 6.2831853f;
            float py = PyreFlight.Rand(t.Seed, 0, 32) * 6.2831853f;
            float pz = PyreFlight.Rand(t.Seed, 0, 33) * 6.2831853f;
            return new Vector3(
                Mathf.Sin(t.Age * 2.3f + px),
                Mathf.Sin(t.Age * 1.9f + py) * 0.65f,
                Mathf.Cos(t.Age * 2.1f + pz)) * amp;
        }

        private void ClearAll(PyreSmoke? smoke)
        {
            _tracker.Clear();
            _hasCaptureUpdate = false;
            _hasCutUpdate = false;
            _captureAlpha = 0f;
            smoke?.ClearPlaced(OpeningGroup);
        }

        private void ReleaseAll(PyreSmoke? smoke)
        {
            if (smoke != null)
            {
                for (int i = 0; i < PyreflyCardTracker.MaxTracked; i++)
                {
                    ref var t = ref _tracker.Slot(i);
                    if (t.Active && t.Handle.IsValid) smoke.ReleasePlaced(t.Handle);
                }
            }
            _tracker.Clear();
            _hasCaptureUpdate = false;
            _hasCutUpdate = false;
            _captureAlpha = 0f;
        }

        public override void Kill()
        {
            for (int i = 0; i < _programActive.Length; i++) _programActive[i] = false;
            ClearAll(Smoke);
        }
    }
}
