#nullable enable
using UnityEngine;

namespace FFXU.Runtime.Battle.Ragdolls
{
    /// <summary>
    /// Lane B345: what a body falls through, chosen once per fall from the battle's own underwater flag (FXBV header byte
    /// 50, <see cref="UI.Battle.BattleView.WaterBattle"/>: the formation's own flag, the one the underwater look reads).
    /// In air a body falls and lies as it always has. Under water it has almost no weight: it hovers above the floor
    /// at its own height (so bodies never stack), held there by a soft spring, slowed by the water (linear and angular
    /// drag) and moved by a slow drift and tumble that fades out, so the body settles and rests where it floats long
    /// before the battle ends. One rule for every underwater battle; no room list.
    /// </summary>
    internal readonly struct RagdollMedium
    {
        public readonly bool Water;
        /// <summary>The bodies' own drag (Rigidbody linear and angular damping).</summary>
        public readonly float LinearDamping, AngularDamping;
        /// <summary>The hips' height above the floor it floats at, in body sizes (0: none, it lies on the floor).</summary>
        public readonly float Hover;
        /// <summary>The hover spring's stiffness (1/s²) and how much of gravity is left (net weight after buoyancy).</summary>
        public readonly float Spring, Weight;
        /// <summary>The drift's acceleration and the tumble's angular acceleration at their start, in body sizes/s² and rad/s².</summary>
        public readonly float Drift, Tumble;
        /// <summary>Game seconds over which the drift and tumble fade out (after that the body rests where it floats).</summary>
        public readonly float Settle;
        /// <summary>How high above the floor the hips may go before they are pulled back, in body sizes.</summary>
        public readonly float Ceiling;
        /// <summary>
        /// Lane B462: the water's current (<see cref="RagdollCurrent"/>) on a floating body for as long as it floats: its
        /// push in body sizes/s² and its turn in rad/s² at the current's full strength (0 in air), and how far the body
        /// may sway from where it came to float before a soft tether brings it back, in body sizes.
        /// </summary>
        public readonly float Flow, Turn, Tether;

        private RagdollMedium(bool water, float linear, float angular, float hover, float spring, float weight, float drift, float tumble, float settle,
            float ceiling, float flow = 0, float turn = 0, float tether = 0)
        {
            Water = water; LinearDamping = linear; AngularDamping = angular; Hover = hover; Spring = spring; Weight = weight;
            Drift = drift; Tumble = tumble; Settle = settle; Ceiling = ceiling; Flow = flow; Turn = turn; Tether = tether;
        }

        /// <summary>A fall through air: as R5 made it (gravity, light drag, nothing else).</summary>
        public static readonly RagdollMedium Air = new RagdollMedium(false, .3f, 2f, 0, 0, 1, 0, 0, 0, 1.6f);

        /// <summary>
        /// Under water: 4% of the body's weight is left (it sinks very slowly where nothing holds it), the hover spring
        /// holds the hips about a body above the floor (high enough that the hanging legs clear it; the 4% left sinks them
        /// about 2.4 units below the spring's target, <see cref="RestHeight"/>), the water's drag is several times the air's,
        /// and the drift and tumble of the fall fade out over 9 s of game time. Lane B462 (owner, build 206: "they just float
        /// there static"): after that the water's current keeps every floating body swaying and turning for good, the
        /// flora's own field, about a fifth of a body each way, tethered within half a body of where it came to float.
        /// </summary>
        public static readonly RagdollMedium Under = new RagdollMedium(true, 1.6f, 3.2f, .95f, 1.4f, .04f, .09f, .55f, 9f, 1.5f, .26f, 1.7f, .5f);

        /// <summary>
        /// The medium for the game's water bits (<see cref="UI.Battle.BattleView.Water"/>; -1 from a library without
        /// them): under water when the battle's own flag is set, air otherwise. <paramref name="forced"/> (the
        /// <c>--ragdoll-medium=air|water</c> dev flag) wins when given.
        /// </summary>
        public static RagdollMedium For(int water, string? forced = null)
        {
            if (forced == "water") return Under;
            if (forced == "air") return Air;
            return water >= 0 && (water & UI.Battle.BattleView.WaterBattle) != 0 ? Under : Air;
        }

        /// <summary>How much of the drift and tumble is left <paramref name="age"/> game seconds after the fall (1..0, smooth).</summary>
        public float Fade(float age) => Settle <= 0 ? 0 : 1 - RagdollReturn.Smooth(age / Settle);

        /// <summary>
        /// The slow drift for body <paramref name="seed"/> at <paramref name="age"/> game seconds (an acceleration, in
        /// body sizes/s², before <see cref="Fade"/>): smooth, a few seconds a sway, different for each body.
        /// </summary>
        public Vector3 DriftAt(float age, int seed)
        {
            float p = seed * 2.399f;
            return Drift * new Vector3(Mathf.Sin(age * .41f + p), .35f * Mathf.Sin(age * .27f + 2 * p), Mathf.Sin(age * .33f + 3 * p + 1));
        }

        /// <summary>The slow tumble for body <paramref name="seed"/> (an angular acceleration, rad/s², before <see cref="Fade"/>).</summary>
        public Vector3 TumbleAt(float age, int seed)
        {
            float p = seed * 1.618f + .7f;
            return Tumble * new Vector3(Mathf.Sin(age * .31f + p), Mathf.Sin(age * .23f + 2 * p), Mathf.Sin(age * .37f + 3 * p));
        }

        /// <summary>
        /// The spring's target for body <paramref name="seed"/> (<see cref="RagdollDirector.FreeSeed"/>: 0, 1, 2 for the
        /// bodies afloat together), in units above the floor: spread so bodies don't stack.
        /// </summary>
        public float HoverHeight(float size, int seed) => Hover <= 0 ? 0 : (Hover + .1f * (seed % 3)) * size;

        /// <summary>
        /// Where the hips come to rest, in units above the floor: the spring's target less the droop of what is left of
        /// the body's weight (<see cref="Weight"/> · g / <see cref="Spring"/>, about 2.4 units under water), clamped to
        /// at least 0 so small models never target below the floor.
        /// </summary>
        public float RestHeight(float size, int seed, float gravity) =>
            Hover <= 0 ? 0 : Mathf.Max(0, HoverHeight(size, seed) - (Spring > 0 ? Weight * gravity / Spring : 0));

        /// <summary>
        /// Lane B462: the current's push on body <paramref name="seed"/> (an acceleration in units/s²) with its hips at
        /// <paramref name="hips"/> and the current's clock at <paramref name="clock"/>, and its turn (rad/s²). Zero in air.
        /// </summary>
        public (Vector3 Push, Vector3 Turn) Current(Vector3 hips, double clock, int seed, float size)
        {
            if (Flow <= 0) return (Vector3.zero, Vector3.zero);
            var flow = RagdollCurrent.Flow(hips, clock, seed);
            return (flow * (Flow * size), RagdollCurrent.TurnOf(flow) * Turn);
        }

        /// <summary>
        /// Lane B462: the tether's pull (units/s², level) on hips <paramref name="off"/> units (level) from where the body
        /// came to float: nothing within <see cref="Tether"/> body sizes, then a soft spring, so the current never carries
        /// a body away whatever it does.
        /// </summary>
        public Vector3 Tie(Vector3 off, float size)
        {
            off.y = 0;
            float d = off.magnitude, free = Tether * size;
            if (Tether <= 0 || d <= free) return Vector3.zero;
            return -off / d * ((d - free) * Spring * 2);
        }

        /// <summary>
        /// Settled under water (nothing is added, so the body can sleep where it floats): within 0.15 body sizes of
        /// <see cref="RestHeight"/> and slow; once settled, it stays so until knocked 0.4 body sizes off or moving
        /// at 0.2 body sizes a second (no switching on and off at the band's edge).
        /// </summary>
        public bool Settled(bool was, float above, float rising, float size, int seed, float gravity)
        {
            float off = Mathf.Abs(above - RestHeight(size, seed, gravity)), speed = Mathf.Abs(rising);
            return was ? off < .4f * size && speed < .2f * size : off < .15f * size && speed < .05f * size;
        }

        /// <summary>
        /// The vertical acceleration on every body of a rig whose hips are <paramref name="above"/> units above the floor and
        /// rising at <paramref name="rising"/> units/s: the spring to the hover height, damped, less what is left of its weight.
        /// </summary>
        public float Lift(float above, float rising, float size, int seed, float gravity)
        {
            if (!Water) return 0;
            float target = HoverHeight(size, seed);
            float lift = Spring * (target - above) - 2 * Mathf.Sqrt(Spring) * rising - Weight * gravity;
            // never more than gravity itself either way: a gentle hold, never a launch
            return Mathf.Clamp(lift, -gravity, gravity);
        }

        public override string ToString() => Water ? $"water (hover {Hover:F2}, drag {LinearDamping:F1}/{AngularDamping:F1}, settles in {Settle:F0} s)" : "air";
    }
}
