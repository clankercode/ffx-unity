// FFXU (lane B59, intro-fire): replaces the opening campfire scene's (map 0x15d, znkd06) pyrefly cards
// with the already-landed PyreSmoke effect (Runtime/Effects/Remaster/PyreSmoke.cs) in Remastered.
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
        /// <summary>The znkd06 field programs that draw the opening's spiral pyrefly cards (14592_19_0_0_512_256).</summary>
        internal static readonly string[] Keys =
        {
            "znkd06-fp5",  // foreground pyreflies rising beside the party and campfire
            "znkd06-fp6",  // mid-distance pyreflies rising over the Zanarkand ruins (left/rear)
            "znkd06-fp17", // mid-distance pyreflies rising over the ruins (right)
        };

        private struct Emitter
        {
            public bool Active;
            public Vector3 Base;
            public float Radius;
            public float Flight;
            public float Timer;
            public float Interval;
            public uint Serial;
        }

        private readonly Emitter[] _emitters = new Emitter[Keys.Length];
        private readonly PyreSmoke? _explicitSmoke;
        private int _started;

        internal OpeningPyreflies(PyreSmoke? smoke = null)
        {
            _explicitSmoke = smoke;
            for (int i = 0; i < _emitters.Length; i++)
            {
                _emitters[i].Interval = i == 0 ? 2.15f : 2.85f;
                _emitters[i].Serial = (uint)(0x15D00 + i * 97 + 1);
            }
        }

        private PyreSmoke? Smoke => _explicitSmoke ?? EffectReplacements.Find(EffectReplacements.DeathKey) as PyreSmoke;

        public override int Started => _started;
        public override int Showing
        {
            get
            {
                int n = 0;
                for (int i = 0; i < _emitters.Length; i++) if (_emitters[i].Active) n++;
                return n;
            }
        }
        public override string Describe() => $"{Showing} opening pyrefly emitter(s) feeding landed PyreSmoke ({_started} burst(s))";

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

        private static int IndexOf(string? id)
        {
            if (id == null) return -1;
            for (int i = 0; i < Keys.Length; i++)
                if (string.Equals(Keys[i], id, StringComparison.Ordinal)) return i;
            return -1;
        }

        public override void OnStart(string id, in EffectContext c)
        {
            int idx = IndexOf(id);
            if (idx < 0) return;
            var smoke = Smoke;
            if (smoke == null || !PyreSmoke.Available) return;

            ref var em = ref _emitters[idx];
            em.Active = true;
            em.Timer = idx * 0.65f;
            UpdateBounds(idx, id, c.Anchor, c.Camera);

            // Seed two staggered bursts past PyreFlight.Flash (no death-explosion flash) so pyreflies are
            // already rising naturally as soon as the scene fades in.
            Emit(smoke, ref em, PyreFlight.Flash + 1.35f + idx * 0.25f);
            Emit(smoke, ref em, PyreFlight.Flash + 0.05f);
        }

        public override void OnStop(string id, in EffectContext c)
        {
            int idx = IndexOf(id);
            if (idx < 0) return;
            _emitters[idx].Active = false;
        }

        public override void Tick(string id, in EffectContext c)
        {
            int idx = IndexOf(id);
            if (idx < 0) return;
            var smoke = Smoke;
            if (smoke == null || !PyreSmoke.Available) return;

            ref var em = ref _emitters[idx];
            if (!em.Active)
            {
                OnStart(id, c);
                return;
            }
            UpdateBounds(idx, id, c.Anchor, c.Camera);
            if (c.Dt <= 0f) return;

            em.Timer += c.Dt;
            if (em.Timer >= em.Interval)
            {
                em.Timer -= em.Interval;
                if (em.Timer >= em.Interval) em.Timer = 0f;
                Emit(smoke, ref em, PyreFlight.Flash + 0.02f);
            }
        }

        private void UpdateBounds(int idx, string id, in Matrix4x4 anchor, Camera? camera)
        {
            ref var em = ref _emitters[idx];
            Vector3 centre = anchor.GetColumn(3);
            float radius = idx == 0 ? 16f : 14f;
            float flight = idx == 0 ? 22f : 26f;

            var draw = EffectsRuntime.Instance?.Draw;
            if (draw != null && MeasureEmitter(draw.Capture, draw.IdOf, id, out var measuredBase, out float r, out float h))
            {
                centre = measuredBase;
                radius = r;
                flight = Mathf.Clamp(h * 0.85f, 12f, 34f);
            }
            else
            {
                centre.y -= 6f;
            }

            em.Base = centre;
            em.Radius = radius;
            em.Flight = camera != null ? Mathf.Max(flight, PyreSmoke.FlightScale(radius * 0.55f, centre, camera)) : flight;
        }

        private void Emit(PyreSmoke smoke, ref Emitter em, float startTime)
        {
            uint seed = em.Serial * 2654435761u + 17u;
            em.Serial++;
            // Slight random drift in spawn centre inside the emitter's footprint so bursts don't repeat identically.
            float ox = (PyreFlight.Rand(seed, 0, 71) * 2f - 1f) * em.Radius * 0.35f;
            float oz = (PyreFlight.Rand(seed, 0, 72) * 2f - 1f) * em.Radius * 0.35f;
            Vector3 pos = new Vector3(em.Base.x + ox, em.Base.y, em.Base.z + oz);
            smoke.Play(pos, em.Radius, seed, 0, startTime, em.Flight);
            _started++;
        }

        private static bool MeasureEmitter(EffectDrawView.Frame frame, Func<int, string?> idOf, string targetId, out Vector3 basePos, out float radius, out float height)
        {
            basePos = default;
            radius = 15f;
            height = 24f;
            Vector3 min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            Vector3 max = new Vector3(float.MinValue, float.MinValue, float.MinValue);
            bool found = false;

            for (int i = 0; i < frame.Draws.Count; i++)
            {
                var d = frame.Draws[i];
                if (d.Pass > EffectDrawView.PassDtt || d.Vertices == 0) continue;
                if (!string.Equals(idOf(i), targetId, StringComparison.Ordinal)) continue;
                int end = Math.Min(d.First + d.Vertices, frame.Positions.Length);
                for (int v = d.First; v < end; v++)
                {
                    var p = frame.Positions[v];
                    if (!EffectDrawView.ValidPoint(p)) continue;
                    if (p.x < min.x) min.x = p.x;
                    if (p.y < min.y) min.y = p.y;
                    if (p.z < min.z) min.z = p.z;
                    if (p.x > max.x) max.x = p.x;
                    if (p.y > max.y) max.y = p.y;
                    if (p.z > max.z) max.z = p.z;
                    found = true;
                }
            }

            if (!found) return false;
            float spanX = max.x - min.x;
            float spanY = max.y - min.y;
            float spanZ = max.z - min.z;
            radius = Mathf.Clamp(Mathf.Max(spanX, spanZ) * 0.42f, 8f, 26f);
            height = Mathf.Clamp(spanY, 12f, 40f);
            basePos = new Vector3((min.x + max.x) * 0.5f, min.y + spanY * 0.15f, (min.z + max.z) * 0.5f);
            return true;
        }

        public override void Kill()
        {
            bool hadActive = false;
            for (int i = 0; i < _emitters.Length; i++)
            {
                hadActive |= _emitters[i].Active;
                _emitters[i].Active = false;
                _emitters[i].Timer = 0f;
            }
            if (hadActive) Smoke?.Kill();
        }
    }
}
