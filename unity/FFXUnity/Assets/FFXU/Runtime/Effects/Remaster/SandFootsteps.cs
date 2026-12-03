// FFXU (lane R1, fx-remaster): footsteps in sand, recreated.
using System;
using FFXU.Api;
using UnityEngine;

namespace FFXU.Runtime.Effects.Remaster
{
    /// <summary>
    /// The replacement of the game's walk effect on sand (<see cref="FootSurfaces.Sand"/>): each step leaves a
    /// footprint (<see cref="Footprints"/>) and kicks up a puff of sand. The step's sound and timing stay the game's.
    /// Other surfaces register their own replacement under <see cref="EffectReplacements.FootstepKey"/>.
    /// </summary>
    public sealed partial class SandFootsteps : EffectReplacement
    {
        /// <summary>A character's height the sizes below are for, world units; a print is about a seventh of it.</summary>
        public const float CharacterHeight = 17;
        /// <summary>The print's box, world units: the sole fills about 0.93 of its length and 0.6 of its width (the rest is the pushed-up rim).</summary>
        public float PrintLength = 3.1f, PrintWidth = 1.95f;
        /// <summary>
        /// The print is projected down from this far above the ground (the character's root height under the foot)
        /// and lands on what is within Reach below that: enough for a slope, too little to reach the leg.
        /// </summary>
        public float Lift = 0.7f, Reach = 2.4f;
        /// <summary>A print's life, effect seconds: between these, by the step.</summary>
        public float MinLife = 8, MaxLife = 15;

        private struct Walker { public int Slot; public Vector3 Root; public double At; }
        private readonly Walker[] _walkers = new Walker[24];
        private Footprints _prints;
        private bool _triedPrints;
        private readonly Transform _parent;
        private int _started;
        private double _now;
        private bool _gamma = true;
        /// <summary>For the checks: steps whose heading came from the character's movement, and from its facing.</summary>
        public int ByMovement { get; private set; }
        public int ByFacing { get; private set; }
        /// <summary>For the checks: the mean of facing . movement over the steps that had both (1: the facing is the heading).</summary>
        public float FacingAgreement => _agreed == 0 ? 0 : _agreement / _agreed;
        private float _agreement, _footHeight;
        private int _agreed;

        public SandFootsteps(Transform parent)
        {
            _parent = parent;
            for (int i = 0; i < _walkers.Length; i++) _walkers[i].Slot = -1;
        }

        public override int Started => _started;
        public override int Showing => _prints?.Alive ?? 0;
        public override string Describe() =>
            $"{Showing} footprint(s) of {_prints?.Made ?? 0}, headings {ByMovement} by movement and {ByFacing} by facing (agreement {FacingAgreement:F2}), foot {(_started == 0 ? 0 : _footHeight / _started):F2} above the root; {_prints?.Describe() ?? "no footprints"}";

        public override bool Accepts(in FxEvent e) => e.Kind == FxEvent.Footstep;

        public override void OnEvent(in FxEvent e, in EffectContext c)
        {
            _started++;
            // made at the first step taken: under Classic there is no pool and no pass at all
            if (!_triedPrints) { _triedPrints = true; _prints = Footprints.Create(); }
            var foot = e.Position;
            var root = c.Actor != null ? c.Actor.position : foot;
            _footHeight += foot.y - root.y;
            // Where the character is going: from where it was at its last step, else the way it faces.
            var facing = c.Actor != null ? Flat(-c.Actor.forward) : Vector3.zero;
            var heading = Vector3.zero;
            int w = Find(e.Slot);
            if (w >= 0 && c.Time - _walkers[w].At < 1.5)
            {
                var moved = Flat(root - _walkers[w].Root);
                if (moved.sqrMagnitude > 0.25f)
                {
                    heading = moved.normalized;
                    if (facing != Vector3.zero) { _agreement += Vector3.Dot(heading, facing.normalized); _agreed++; }
                }
            }
            if (heading != Vector3.zero) ByMovement++;
            else if (facing != Vector3.zero) { heading = facing.normalized; ByFacing++; }
            Remember(w, e.Slot, root, c.Time);

            // 0 a run, 1 a walk: a run lands harder
            float strength = e.SoundKind == 0 ? 1f : 0.7f;
            float seed = (e.Serial * 0.61803399f) % 1f;
            if (heading != Vector3.zero && _prints != null)
            {
                // the foot is to one side of the way the character goes (Unity's cross: +y is its right)
                bool left = Vector3.Cross(heading, foot - root).y < 0;
                float life = Mathf.Lerp(MinLife, MaxLife, (e.Serial * 0.754877666f) % 1f);
                // many walkers at once: shorter lives, so the pool's oldest has faded before it is taken over
                life *= Mathf.Clamp(1.5f - _prints.Alive / (float)Footprints.Capacity, 0.5f, 1f);
                var ground = new Vector3(foot.x, c.Actor != null ? root.y : foot.y, foot.z);
                _prints.Add(c.Time, ground + Vector3.up * Lift, heading, left, PrintLength, PrintWidth, Reach, life, seed, 0.75f + 0.25f * strength);
            }
            Puff(foot, heading, strength, c);
        }

        partial void Puff(Vector3 foot, Vector3 heading, float strength, in EffectContext c);
        partial void AdvancePuffs(float dt);
        partial void ClearPuffs();
        partial void DisposePuffs();

        public override void Tick(string id, in EffectContext c)
        {
            _now = c.Time; _gamma = c.Gamma;
            _prints?.Advance(c.Time, c.Gamma);
            AdvancePuffs(c.Dt);
        }

        public override void Kill()
        {
            _prints?.Clear();
            ClearPuffs();
            for (int i = 0; i < _walkers.Length; i++) _walkers[i].Slot = -1;
        }

        public override void Dispose() { _prints?.Dispose(); DisposePuffs(); }

        private static Vector3 Flat(Vector3 v) { v.y = 0; return v; }
        private int Find(int slot)
        {
            for (int i = 0; i < _walkers.Length; i++) if (_walkers[i].Slot == slot) return i;
            return -1;
        }
        private void Remember(int at, int slot, Vector3 root, double time)
        {
            if (at < 0)
            {
                at = 0;
                for (int i = 0; i < _walkers.Length; i++)
                {
                    if (_walkers[i].Slot < 0) { at = i; break; }
                    if (_walkers[i].At < _walkers[at].At) at = i;
                }
            }
            _walkers[at] = new Walker { Slot = slot, Root = root, At = time };
        }

        /// <summary>The scene's light on the sand, as a colour the puffs are multiplied by (display values, about 1).</summary>
        public static Color SceneLight(Snapshot s)
        {
            if (s == null || !s.Look.Valid) return Color.white;
            var sum = s.Look.CharacterAmbient;
            var lights = s.Look.Lights;
            for (int i = 0; i < lights.Count; i++) sum += lights[i].Colour * (lights[i].Level * 0.5f);
            float most = Mathf.Max(sum.x, Mathf.Max(sum.y, sum.z));
            if (most < 1e-3f) return Color.white;
            // keep the tint, bound the level: night sand is dim, noon sand is not blown out
            float level = Mathf.Clamp(most, 0.35f, 1.15f);
            sum *= level / most;
            return new Color(sum.x, sum.y, sum.z, 1);
        }
    }
}
