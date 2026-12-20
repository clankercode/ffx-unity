// FFXU (lane R1b, pyreflies): where a PyreSmoke pyrefly is, and where its smoke is, as functions of its age.
using UnityEngine;

namespace FFXU.Runtime.Effects.Remaster
{
    /// <summary>One pyrefly of a burst: everything its flight depends on, made once at the death.</summary>
    public struct PyreFly
    {
        /// <summary>The point on the fiend's body it leaves from (world).</summary>
        public Vector3 Start;
        /// <summary>Its angle round the burst's upright axis and its distance from it at the start (world units).</summary>
        public float Theta0, Rho0;
        /// <summary>Burst seconds before it leaves the body, and seconds it shines after that.</summary>
        public float Delay, Life;
        /// <summary>How fast it circles the axis (radians a second, either way), rises and is thrown out (burst radii).</summary>
        public float Omega, Rise, Kick;
        /// <summary>Its colour's place on the palette (0..1), its size (about 1) and a seed for the shader (0..1).</summary>
        public float Hue, Size, Seed;
        /// <summary>The phases and rates of its wandering on three axes.</summary>
        public Vector3 Phase, Rate;
        /// <summary>Precomputed constants for <see cref="PyreFlight.Head"/> (avoids per-sample trig/sign calls).</summary>
        public float SinPhaseX, PhiRate;
    }

    /// <summary>
    /// The flight of PyreSmoke's pyreflies. Every place is a function of a fly's age alone (seconds since it left the
    /// body), so a picture depends only on how much game time has passed: the same at any frame rate, still while
    /// the game is paused, faster with the game's speed. A fly leaves a point of the fiend's body, is thrown out a
    /// little, then circles the burst's upright axis while it rises, faster and faster, wandering as it goes. Its
    /// smoke is what it left behind: each trail point is where the fly was when it was made, drifting upwards and
    /// sideways since. A trail point is made at every exact multiple of <see cref="Step"/> of the fly's age, so the
    /// trail does not swim from frame to frame.
    /// </summary>
    public static class PyreFlight
    {
        /// <summary>Seconds of smoke a fly trails, and the time between its points.</summary>
        public const float History = 1.3f;
        /// <summary>Trail points at most: one every <see cref="Step"/>, the newest and the oldest end.</summary>
        public const int MaxSamples = 34;
        public const float Step = History / 32f;
        /// <summary>Seconds the death's flash lasts.</summary>
        public const float Flash = 0.6f;   // the shader fades it out by then (FfxuPyreSmoke.shader Flash)

        /// <summary>A well-mixed 32-bit hash of three words (PCG's output step).</summary>
        public static uint Hash(uint seed, uint index, uint k)
        {
            uint h = seed * 747796405u + index * 2891336453u + k * 1181783497u + 2654435769u;
            h = ((h >> (int)((h >> 28) + 4u)) ^ h) * 277803737u;
            h = (h >> 22) ^ h;
            h ^= h >> 15; h *= 0x2c1b3c6du; h ^= h >> 12;
            return h;
        }
        /// <summary>A number in [0, 1) from three words.</summary>
        public static float Rand(uint seed, uint index, uint k) => (Hash(seed, index, k) >> 8) * (1f / 16777216f);

        /// <summary>
        /// When the <paramref name="index"/>th of <paramref name="count"/> flies leaves the body (burst seconds): the
        /// first after 0.06 s, the others over about 1.2 s in uneven gaps (short ones, now and then a pause), the last
        /// two later still. Increasing with the index. A larger death spreads the same uneven pattern over longer:
        /// the whole release is scaled by sqrt(count / 12), so the approved 12-fly timing is unchanged and 64 flies
        /// take about 2.31 times as long to leave.
        /// </summary>
        public static float LeaveAt(uint seed, int index, int count)
        {
            float Gap(int g) { float r = Rand(seed, (uint)g, 40); return r < 0.3f ? 0.25f + 2.2f * r : 0.15f + 0.3f * r; }
            int main = count > 4 ? count - 2 : count;
            float total = 0, upTo = 0;
            for (int g = 1; g < main; g++) { float gap = Gap(g); total += gap; if (g <= index) upTo += gap; }
            float at = 0.06f + (total > 0 ? 1.15f * upTo / total : 0);
            if (index >= main) at += (index - main + 1) * (0.25f + 0.2f * Rand(seed, (uint)index, 41));
            // B581: the release stretches with the count up to the old 64-fly cap (about 2.8 s); a bigger body's
            // swarm leaves denser over the same time rather than trickling out for five seconds
            return at * Mathf.Sqrt(Mathf.Clamp(count, 1, StretchCap) / (float)PyreSmoke.Flies);
        }

        /// <summary>The count past which a burst's release no longer lasts longer (B581: the pre-B581 fly cap).</summary>
        public const int StretchCap = 64;

        /// <summary>The <paramref name="index"/>th of <paramref name="count"/> flies of a burst at <paramref name="centre"/>.</summary>
        public static PyreFly Make(Vector3 centre, float radius, Vector3 start, uint seed, int index, int count)
        {
            uint i = (uint)index;
            float R(uint k) => Rand(seed, i, k);
            var f = new PyreFly { Start = start };
            var flat = new Vector2(start.x - centre.x, start.z - centre.z);
            f.Rho0 = flat.magnitude;
            f.Theta0 = f.Rho0 > 1e-4f ? Mathf.Atan2(flat.y, flat.x) : R(0) * 2 * Mathf.PI;
            // they leave the body one after another over a little more than a second, as the game's do, but not
            // evenly: in twos and threes with pauses between (each gap a hash of the burst and the gap's number, so
            // every fly sees the same sums), and the last two linger behind, then drift up alone for longer
            f.Delay = LeaveAt(seed, index, count);
            bool late = index >= count - 2 && count > 4;
            f.Life = late ? 3.6f + 0.6f * R(2) : 3.0f + 1.5f * R(2);
            f.Omega = (R(3) < 0.5f ? -1 : 1) * (0.55f + 0.85f * R(4));
            f.Rise = 0.45f + 0.35f * R(5);
            f.Kick = 0.3f + 0.45f * R(6);
            f.Hue = R(7);
            f.Size = 0.8f + 0.45f * R(8);
            f.Seed = R(9);
            f.Phase = new Vector3(R(10), R(11), R(12)) * (2 * Mathf.PI);
            f.Rate = new Vector3(0.8f + 0.9f * R(13), 0.7f + 0.8f * R(14), 0.8f + 0.9f * R(15));
            f.SinPhaseX = Mathf.Sin(f.Phase.x);
            f.PhiRate = Mathf.Sign(f.Omega) * (3.0f + 3.5f * f.Rate.x);
            return f;
        }

        /// <summary>Where the fly is at <paramref name="age"/> seconds after it left the body (0: its start point).</summary>
        public static Vector3 Head(in PyreFly f, Vector3 centre, float radius, float age)
        {
            float t = age > 0f ? age : 0f;
            float theta = f.Theta0 + f.Omega * t + 0.4f * (Mathf.Sin(1.3f * t + f.Phase.x) - f.SinPhaseX);
            // thrown out a little, then spreading slowly as they rise: the burst opens and thins out
            float rho = f.Rho0 + radius * (f.Kick * (1f - Mathf.Exp(-t * (1f / 0.3f))) + 0.17f * t);
            // they rise, and faster as they go: spirits drawn upwards
            float y = f.Start.y + radius * (f.Rise * t + 0.2f * t * t);
            float wFrac = t < 0.6f ? t * (1f / 0.6f) : 1f;
            float wander = radius * 0.24f * wFrac;
            // the spiral: a tight turn round its own path, a turn or two a second, as it rises
            float cFrac = t < 0.5f ? t * 2f : 1f;
            float coil = radius * 0.2f * cFrac;
            float phi = f.Phase.z + f.PhiRate * t;
            return new Vector3(
                centre.x + rho * Mathf.Cos(theta) + wander * Mathf.Sin(f.Rate.x * t + f.Phase.x) + coil * Mathf.Cos(phi),
                y + wander * 0.6f * Mathf.Sin(f.Rate.y * t + f.Phase.y) + coil * 0.35f * Mathf.Sin(phi * 0.5f),
                centre.z + rho * Mathf.Sin(theta) + wander * Mathf.Sin(f.Rate.z * t + f.Phase.z) + coil * Mathf.Sin(phi));
        }

        /// <summary>
        /// The smoke the fly made at age <paramref name="made"/>, at age <paramref name="age"/>: where the fly was
        /// then, risen and drifted since.
        /// </summary>
        public static Vector3 Smoke(in PyreFly f, Vector3 centre, float radius, float made, float age)
        {
            var at = Head(f, centre, radius, made);
            float since = Mathf.Max(0, age - made);
            float a = 2.1f * made + f.Phase.y;
            return at + radius * since * new Vector3(0.12f * Mathf.Sin(a), 0.22f, 0.12f * Mathf.Cos(a));
        }

        /// <summary>How brightly the fly shines at <paramref name="age"/> (0..1): a quick rise, a fade at its end.</summary>
        public static float Light(in PyreFly f, float age)
        {
            if (age < 0 || age > f.Life) return 0;
            // a soft bloom as it leaves the body, a long quiet fade at its end
            float rise = Mathf.Clamp01(age / 0.35f), fall = Mathf.Clamp01((f.Life - age) / 1.6f);
            return rise * rise * (3 - 2 * rise) * fall * fall * (3 - 2 * fall);
        }

        /// <summary>Burst seconds after which nothing of the fly shows (its smoke gone too).</summary>
        public static float End(in PyreFly f) => f.Delay + f.Life + History;

        /// <summary>
        /// The ages at which the trail points to draw were made, newest first: the head (or where it went out), then
        /// every multiple of <see cref="Step"/> younger than <see cref="History"/>, then the trail's oldest end. The
        /// number written; 0 or 1 is no trail.
        /// </summary>
        public static int TrailAges(float age, float life, float[] into)
        {
            float newest = Mathf.Min(age, life), oldest = Mathf.Max(0, age - History);
            if (newest <= oldest || into.Length < 2) return 0;
            int n = 0;
            into[n++] = newest;
            // the multiples of Step below the newest (a hair's room, so a sum of frame times that lands on a multiple
            // takes the same points whatever the frames were)
            long k = (long)System.Math.Floor(newest / Step - 1e-4);
            const float room = Step * 1e-3f;
            for (; k >= 0 && n < into.Length - 1; k--)
            {
                float t = k * Step;
                if (t <= oldest + room) break;
                if (t < newest - room) into[n++] = t;
            }
            into[n++] = oldest;
            return n;
        }
    }
}
