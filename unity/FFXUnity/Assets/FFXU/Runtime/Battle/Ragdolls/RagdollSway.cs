#nullable enable
using UnityEngine;

namespace FFXU.Runtime.Battle.Ragdolls
{
    /// <summary>
    /// Lane B488: a settled underwater body asleep where it floats (nothing simulated for it) and drawn swaying in the
    /// current. The push and the turn <see cref="RagdollDirector.Float"/> would give its bodies are worked out at the hips as
    /// they are drawn and integrated as one free body with the medium's drag, so the sway keeps the simulated body's size;
    /// the whole body moves with the hips (its limbs keep their pose). The bodies stay asleep where they were
    /// (<see cref="Pivot"/>); the bones are drawn <see cref="Offset"/> from there, turned <see cref="Turn"/> about it. When
    /// something reaches the body it wakes where it is drawn (<c>RagdollRig.Rouse</c>) with the sway's <see cref="Speed"/>
    /// and <see cref="Spin"/>. Kept by the rig (<c>RagdollRig.Sway</c>); no allocation.
    /// </summary>
    internal struct RagdollSway
    {
        /// <summary>
        /// Game seconds a body must float about its rest height (the medium's band: within 0.15 body sizes, rising or
        /// falling under 0.05 body sizes a second) before it sleeps.
        /// </summary>
        public const float CalmSeconds = 1f;
        /// <summary>
        /// How much of a free body's turn the hips of a jointed body show under the same torque when its limbs hang from
        /// them and hold them back: for a rig whose own share was never measured (<see cref="Share"/>). Measured in
        /// EditMode on the test humanoid, three bodies over 30 s each: 0.27, 0.27, 0.28.
        /// </summary>
        public const float TurnShare = .28f;
        /// <summary>
        /// Lane B488: how much of a free body's turn this body's root shows, measured on the rig while it floated awake
        /// (<c>RagdollRig.TurnShare</c>). It is not one number for every body: the game's models' root is 7-12 % of the
        /// mass and about 1 % of the inertia and turns far more of a free body's turn than the test humanoid's, which is
        /// most of the body's. <see cref="TurnShare"/> until the rig measured its own.
        /// </summary>
        public float Share;
        /// <summary>The most a sleeping body is drawn from where it sleeps, level, in body sizes (the tether keeps it within about half).</summary>
        public const float Most = 1f;

        public bool Asleep;
        /// <summary>Game seconds the body has floated about its rest height (0: it left the band).</summary>
        public float Calm;
        /// <summary>
        /// Lane B488: why the body was kept simulated on its last step, as the director steps it (for the self-test):
        /// <see cref="HeldStill"/> (not yet a calm second at its rest height), <see cref="HeldEasing"/> (its joints' limits
        /// are still easing), <see cref="HeldWave"/> (a wave front is coming for it), <see cref="HeldPusher"/> (a pusher's
        /// capsules are within reach of its).
        /// </summary>
        public int Held;
        public const int HeldStill = 0, HeldEasing = 1, HeldWave = 2, HeldPusher = 3, HeldNone = -1;
        /// <summary>The hips' place when the body fell asleep: what it sways about and turns about.</summary>
        public Vector3 Pivot;
        /// <summary>Where the hips are drawn from the pivot and how they are turned: now, and at the end of the update before.</summary>
        public Vector3 Offset, WasOffset;
        public Quaternion Turn, WasTurn;
        /// <summary>The sway's own speed (units/s) and spin (rad/s): what the bodies are given when the body wakes.</summary>
        public Vector3 Speed, Spin;

        /// <summary>
        /// One step (the physics step's length) under <paramref name="push"/> (units/s², what Float gives every body of the
        /// rig) and <paramref name="tumble"/> (rad/s², what Float gives its hips), dragged as a body of the medium is.
        /// Never more than <see cref="Most"/> body sizes from the pivot, level.
        /// </summary>
        public void Advance(in RagdollMedium medium, Vector3 push, Vector3 tumble, float size)
        {
            float dt = RagdollClock.Step;
            Speed = (Speed + push * dt) * (1 - medium.LinearDamping * dt);
            Offset += Speed * dt;
            var level = Offset;
            level.y = 0;
            float d = level.magnitude, most = Most * size;
            if (d > most) { level *= most / d; Offset = new Vector3(level.x, Offset.y, level.z); }
            Spin = (Spin + tumble * ((Share > 0 ? Share : TurnShare) * dt)) * (1 - medium.AngularDamping * dt);
            float angle = Spin.magnitude * dt;
            if (angle > 1e-7f) Turn = Quaternion.AngleAxis(angle * Mathf.Rad2Deg, Spin / angle) * Turn;
        }

        /// <summary>
        /// Where a body at <paramref name="at"/> turned <paramref name="rotation"/> is drawn (and where it wakes). The root
        /// (<paramref name="root"/>) turns about the pivot with the sway; the rest of the body keeps the pose it sleeps in
        /// and goes with the hips.
        /// </summary>
        public void Place(bool root, Vector3 at, Quaternion rotation, out Vector3 position, out Quaternion turn)
        {
            turn = root ? Turn * rotation : rotation;
            position = root ? Pivot + Offset + Turn * (at - Pivot) : at + Offset;
        }
    }
}
