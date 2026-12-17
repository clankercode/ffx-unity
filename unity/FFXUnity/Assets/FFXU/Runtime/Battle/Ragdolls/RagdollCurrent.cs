#nullable enable
using UnityEngine;

namespace FFXU.Runtime.Battle.Ragdolls
{
    /// <summary>
    /// Lane B462: the water's current for floating KO bodies, the same field the under-water flora sways in
    /// (<c>FoliageCurrentOffset</c> in <c>Foliage.hlsl</c>): a warped macro swell that moves the whole place together,
    /// a slower swell of the body's own and a quick ripple, on the flora's own clock (<see cref="Looks.Foliage.FoliageRuntime.CurrentClock"/>,
    /// seconds wrapped at 1024 so every term repeats seamlessly). Every term is a sine with no constant part: a body
    /// pushed by it sways and turns for good but never wanders off. Pure, no allocation.
    /// </summary>
    internal static class RagdollCurrent
    {
        /// <summary>The flora's base frequency (<c>FOLIAGE_W</c>): one turn every 1024 s of its clock.</summary>
        public const double W = 2 * System.Math.PI / 1024;
        /// <summary>The clock's wrap (the flora's).</summary>
        public const double Wrap = 1024;

        /// <summary>
        /// The current at <paramref name="world"/> (battle units) at clock <paramref name="t"/>, for the body numbered
        /// <paramref name="seed"/> (its own swell's phase, as a plant's hash is in the shader): x and z about -1.2..1.2,
        /// y (the ripple's lift) about -0.1..0.1.
        /// </summary>
        public static Vector3 Flow(Vector3 world, double t, int seed)
        {
            float x = world.x, z = world.z;
            float warpX = Mathf.Sin(z * .013f + Mathf.Cos(x * .007f) * 1.1f) * 1.15f;
            float warpZ = Mathf.Cos(x * .011f + Mathf.Sin(z * .008f) * 1.1f) * 1.15f;
            float fieldX = x * .007f + warpX, fieldZ = z * .006f + warpZ;
            float swellX = Sin(t, 150, fieldX), swellZ = Sin(t, 113, fieldZ);
            float ph = Mathf.Repeat(seed * 2.399f, 2 * Mathf.PI);
            float ownX = Sin(t, 197, ph), ownZ = Sin(t, 163, ph * 1.7f + 1.1f);
            float ripple = Sin(t, 530, ph * 2.3f) * .18f;
            return new Vector3(swellX * .76f + ownX * .28f + ripple, ripple * .5f, swellZ * .76f + ownZ * .28f);
        }

        /// <summary>sin(t·n·W + phase), the turn taken in double so a clock near 1024 keeps its precision.</summary>
        private static float Sin(double t, int n, float phase) => Mathf.Sin((float)(t * n * W % (2 * System.Math.PI)) + phase);

        /// <summary>
        /// The turn the current gives a body (an angular acceleration's direction, before the medium's
        /// <see cref="RagdollMedium.Turn"/>): rolled over across the flow, as a push tumbles it, and turned about the
        /// up axis by the ripple and its own swell. Pure.
        /// </summary>
        public static Vector3 TurnOf(Vector3 flow) => new Vector3(flow.z * .6f, flow.x * .5f - flow.z * .5f, -flow.x * .6f);
    }

    /// <summary>
    /// Lane B462: the disturbances big hits and an aeon's landing send through the water. Each is a front spreading from
    /// where it began at <see cref="FrontSpeed"/>; a body is pushed as the front passes it (a smooth pulse over
    /// <see cref="PulseSeconds"/> whose whole push is the hit's kick, less with distance), so the bodies nearer move
    /// first and the far ones a moment later. At most <see cref="Most"/> at once (the oldest gives way). No allocation.
    /// </summary>
    internal sealed class RagdollWaves
    {
        public const int Most = 8;
        /// <summary>How fast a front spreads (4 m/s), and how long its pulse takes to pass a body.</summary>
        public const float FrontSpeed = 4 * RagdollDirector.UnitsPerMetre, PulseSeconds = .6f;

        private struct Wave
        {
            public Vector3 At;
            public double Start;
            public float Reach, Speed;
            /// <summary>The bodies (by <see cref="RagdollBody.Seed"/>) the front has reached.</summary>
            public ulong Reached, Skip;
            public bool On;
        }

        private readonly Wave[] _waves = new Wave[Most];
        private int _next;

        /// <summary>How many are travelling now.</summary>
        public int Count { get { int n = 0; for (int i = 0; i < Most; i++) if (_waves[i].On) n++; return n; } }

        /// <summary>
        /// A disturbance from <paramref name="at"/> at <paramref name="now"/> (game seconds), reaching <paramref name="reach"/>
        /// units, with the kick <paramref name="speed"/> where it began; the body <paramref name="skipSeed"/> (the one hit
        /// directly, already kicked) is passed over.
        /// </summary>
        public void Add(Vector3 at, float reach, float speed, double now, int skipSeed = -1)
        {
            if (!(reach > 0) || !(speed > 0) || !RagdollGuard.Place(at)) return;
            ulong skip = skipSeed is >= 0 and < 64 ? 1ul << skipSeed : 0;
            _waves[_next] = new Wave { At = at, Start = now, Reach = reach, Speed = speed, On = true, Skip = skip };
            _next = (_next + 1) % Most;
        }

        public void Clear() { for (int i = 0; i < Most; i++) _waves[i] = default; _next = 0; }

        /// <summary>The kick (units/s, before the pulse) of the last front <see cref="Push"/> found passing a body.</summary>
        public float LastSpeed { get; private set; }

        /// <summary>
        /// The acceleration (units/s²) on a body whose hips are at <paramref name="hips"/> at <paramref name="now"/>:
        /// the sum of every front passing it, outward from where each began and a little up, and in
        /// <paramref name="spin"/> the tumble about the axis across it (rad/s², as a blast's). Over a front's pulse
        /// they add up to the hit's kick (less with distance) and the blast's tumble. Counts in
        /// <paramref name="reached"/> each front that reached the body (<paramref name="seed"/>) for the first time.
        /// Fronts past their reach end.
        /// </summary>
        public Vector3 Push(Vector3 hips, int seed, double now, out int reached, out Vector3 spin)
        {
            reached = 0;
            spin = Vector3.zero;
            var sum = Vector3.zero;
            ulong bit = seed is >= 0 and < 64 ? 1ul << seed : 0;
            for (int i = 0; i < Most; i++)
            {
                ref var w = ref _waves[i];
                if (!w.On || (w.Skip & bit) != 0) continue;
                double age = now - w.Start;
                if (age > w.Reach / FrontSpeed + PulseSeconds) { w.On = false; continue; }
                var d = hips - w.At; d.y = 0;
                float distance = d.magnitude;
                if (distance > w.Reach) continue;
                float pulse = Pulse((float)(age - distance / FrontSpeed));
                if (pulse <= 0) continue;
                if ((w.Reached & bit) == 0) { w.Reached |= bit; reached++; LastSpeed = w.Speed; }
                var dir = distance > 1e-3f ? d / distance : Vector3.forward;
                float falloff = 1 - .6f * distance / w.Reach;
                sum += (dir + Vector3.up * .55f).normalized * (w.Speed * falloff * pulse);
                spin += Vector3.Cross(Vector3.up, dir) * (5f * falloff * pulse);
            }
            return sum;
        }

        /// <summary>The pulse's shape at <paramref name="tau"/> seconds after the front arrived: a half sine whose integral is 1.</summary>
        public static float Pulse(float tau) =>
            tau <= 0 || tau >= PulseSeconds ? 0 : Mathf.PI / (2 * PulseSeconds) * Mathf.Sin(Mathf.PI * tau / PulseSeconds);

        /// <summary>
        /// Lane B488: how long before a front reaches a body the body is woken for it: the length of its pulse, so a body
        /// asleep and swaying is simulated again by the time the water moves it.
        /// </summary>
        public const float Lead = PulseSeconds;

        /// <summary>
        /// Lane B488: whether a front is passing a body whose hips are at <paramref name="hips"/> now, or will begin to within
        /// <paramref name="lead"/> seconds of <paramref name="now"/> (a sleeping body wakes before it is pushed). Fronts past
        /// their reach end here, as in <see cref="Push"/>; the body <paramref name="seed"/> a front was told to pass over (the
        /// one hit directly) is never reached by it.
        /// </summary>
        public bool Coming(Vector3 hips, int seed, double now, float lead)
        {
            ulong bit = seed is >= 0 and < 64 ? 1ul << seed : 0;
            for (int i = 0; i < Most; i++)
            {
                ref var w = ref _waves[i];
                if (!w.On || (w.Skip & bit) != 0) continue;
                double age = now - w.Start;
                if (age > w.Reach / FrontSpeed + PulseSeconds) { w.On = false; continue; }
                var d = hips - w.At; d.y = 0;
                float distance = d.magnitude;
                if (distance > w.Reach) continue;
                double left = distance / FrontSpeed - age;
                if (left <= lead && left > -PulseSeconds) return true;
            }
            return false;
        }
    }
}
