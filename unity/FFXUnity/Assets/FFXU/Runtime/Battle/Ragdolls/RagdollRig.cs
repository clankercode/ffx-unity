#nullable enable
using System;
using System.Collections.Generic;
using UnityEngine;

namespace FFXU.Runtime.Battle.Ragdolls
{
    /// <summary>Counts what touches a ragdoll's body (for the checks: a monster or an aeon shoving it).</summary>
    internal sealed class RagdollContact : MonoBehaviour
    {
        internal RagdollRig? Rig;
        private void OnCollisionEnter(Collision collision)
        {
            if (Rig != null && collision.rigidbody != null && collision.rigidbody.isKinematic) Rig.Shoves++;
        }
    }

    /// <summary>
    /// A <see cref="RagdollPlan"/> made of physics bodies for one character (lane R5). A limp rig's bodies are
    /// joined and fall; a pusher's are kinematic and follow the game's pose, so a monster or an aeon walking through
    /// a body shoves it. The bodies are not part of the model: they sit in the world unscaled, and the model's bones
    /// are set from them, so the model's own scale and the exporter's flip never reach the physics.
    /// </summary>
    internal sealed class RagdollRig
    {
        /// <summary>
        /// Lane B488: why a rig is checked when it wakes. Fields, not literals in <see cref="Rouse"/> and <see cref="Roused"/>: Mono
        /// makes a method's string literals when it first compiles the method, on the thread that first calls it, and the first
        /// call of <c>Roused</c> is a step of the self-test's cost phase (64 bytes into that frame).
        /// </summary>
        private static readonly string WokenFromItsSway = "woken from its sway", WokenByATouch = "woken by a touch";

        internal struct Part
        {
            public Rigidbody Body;
            public Transform At;
            public CapsuleCollider Capsule;
            public ConfigurableJoint? Joint;
            /// <summary>The bone the body moves, and the bone its capsule is fixed to.</summary>
            public Transform Lead, Fit;
            /// <summary>The capsule in the fit bone's space.</summary>
            public Vector3 Centre;
            public Quaternion Turn;
            /// <summary>The lead bone in the body's space, as the body was posed last.</summary>
            public Vector3 LeadAt;
            public Quaternion LeadTurn;
            /// <summary>The body's last two places (the drawing goes from one to the other between the game's updates).</summary>
            public Vector3 Was, Now;
            public Quaternion WasTurn, NowTurn;
            /// <summary>Where a pusher's body was moved to last.</summary>
            public Vector3 Target;
            public Quaternion TargetTurn;
            /// <summary>
            /// Lane B345: the body's turn in its parent body's frame at the rest pose (the model's bind pose): what its
            /// joint's limits are measured from, and what <see cref="Bend"/> measures against.
            /// </summary>
            public Quaternion RestTurn;
            /// <summary>Lane B345: the joint's limits at the fall (wide enough for the pose it fell in), eased to the plan's.</summary>
            public float SwingFrom, TwistFrom;
            /// <summary>
            /// Lane B488: the fit bone's own size in the world (its axis, as long as its scale makes it) as it was when
            /// <see cref="Grow"/> was last read: how much a collapsed hidden part had shrunk it (<see cref="Unshrink"/>).
            /// Read again only when the bone's size changes.
            /// </summary>
            public float Raw, Grow;
            /// <summary>
            /// Lane B488: the capsule's radius, and half the length of its axis between its hemispheres, in the world (units):
            /// what its footprint covers, level (<see cref="RagdollRig.Gap"/>).
            /// </summary>
            public float Radius, Half;
        }

        public readonly Part[] Parts;
        /// <summary>Lane B488: both ends of every capsule's axis, level, as last read for <see cref="Gap"/> (no allocation).</summary>
        private readonly Vector3[] _ends;
        public readonly RagdollPlan Plan;
        public readonly bool Pusher;
        public readonly GameObject Root;
        /// <summary>The model's size in the world when the rig was made.</summary>
        public readonly float Size;
        public int Shoves;
        public bool Awake { get; private set; }
        /// <summary>
        /// Lane B488: a settled underwater body asleep where it floats, drawn swaying in the current (nothing simulated
        /// for it); <see cref="Asleep"/> while so.
        /// </summary>
        public RagdollSway Sway;
        public bool Asleep => Sway.Asleep;
        /// <summary>
        /// Lane B345: the joints were made about the rest pose (the model's bind pose), not the pose the body fell in.
        /// False for a pusher, a rig made without the rest pose, or the legacy <c>--ragdoll-rest=fall</c>.
        /// </summary>
        public bool FromRest { get; private set; }
        /// <summary>Lane B345: what the body moves through (air, or water: no weight, drag).</summary>
        public RagdollMedium Medium { get; private set; } = RagdollMedium.Air;
        /// <summary>Lane B345: the farthest body from the first at the rest pose (the body's length lying straight).</summary>
        public float RestSpread { get; private set; }
        /// <summary>
        /// Lane B345: game seconds over which a joint's limits go from what the fall pose needed to the plan's. A body that
        /// fell curled (a low-HP kneel, a hit) unfolds over this time instead of snapping open.
        /// </summary>
        public const float EaseTime = 1.2f;
        /// <summary>Degrees added to the fall pose's bend when a joint's limits are widened for it.</summary>
        private const float EaseMargin = 6f, WidestLimit = 177f;
        private float _easeLeft;
        /// <summary>
        /// Lane B345 dev switch (<c>--ragdoll-rest=fall</c>, the self-check's census): joints made about the pose the
        /// body fell in, as before B345 (its limits then hold a curled fall curled). Off: about the rest pose.
        /// </summary>
        internal static bool LegacyFallRest;
        /// <summary>
        /// Lane B278: why this rig can't be given to PhysX (null: it can). A body at a non-finite or absurd place, a turn
        /// that is no rotation or a capsule of no size crashes the native step; the director drops a broken rig (the
        /// game's own pose plays) and logs this once.
        /// </summary>
        public string? Broken { get; private set; }

        private void Break(string why)
        {
            if (Broken != null) return;
            Broken = why;
            // nothing of a broken rig takes part in the next step
            for (int b = 0; b < Parts.Length; b++)
                if (Parts[b].Body != null) { Parts[b].Body.isKinematic = true; Parts[b].Body.detectCollisions = false; }
            // B278 review: out of the physics scene at once. A rig broken by Validate between two steps of one frame (×4:
            // up to eight) would otherwise stay in PhysX, at the place it can't take, until the director drops it after them.
            if (Root != null) Root.SetActive(false);
        }

        /// <summary>Whether a body's place and turn can be given to PhysX; breaks the rig (with the body named) when not.</summary>
        private bool Check(int b, Vector3 position, Quaternion rotation, string when)
        {
            if (!RagdollGuard.On || RagdollGuard.Place(position) && RagdollGuard.Turn(rotation)) return true;
            Break($"body {b} (bone {BoneName(b)}) {when} at {position} turned {rotation}");
            return false;
        }

        private string BoneName(int b) => Parts[b].Lead != null ? Parts[b].Lead.name : "?";

        /// <summary>
        /// After a physics step: whether what the step left can be given to PhysX again (every body at a place it can take,
        /// turned by a rotation, at a speed and spin within reason). Breaks the rig when not. No allocation while all is well.
        /// </summary>
        public bool Validate()
        {
            if (Broken != null) return false;
            if (!RagdollGuard.On) return true;
            for (int b = 0; b < Parts.Length; b++)
            {
                var rb = Parts[b].Body;
                if (!Check(b, rb.position, rb.rotation, "after a step")) return false;
                if (rb.isKinematic) continue;
                if (!RagdollGuard.Speed(rb.linearVelocity, RagdollGuard.MostSpeed) || !RagdollGuard.Speed(rb.angularVelocity, RagdollGuard.MostSpin))
                {
                    Break($"body {b} (bone {BoneName(b)}) moving {rb.linearVelocity} spinning {rb.angularVelocity} after a step");
                    return false;
                }
            }
            return true;
        }

        /// <summary>
        /// The bodies of <paramref name="plan"/> for a skeleton of <paramref name="bones"/> (parents first), made where the
        /// bones are now. Lane B345: a joint's limits are about the pose it is made in, so a limp rig's joints are made
        /// with the bones in their <paramref name="rest"/> pose (each bone's local pose at rest, the model's bind pose:
        /// limits about a body lying straight), then the bodies go back to where the bones are now. A joint the fall pose
        /// bends past its limits starts with them widened to fit and eases to the plan's over <see cref="EaseTime"/>
        /// (<see cref="Ease"/>): a body that fell curled unfolds, and nothing snaps. Without <paramref name="rest"/> (or
        /// with <see cref="LegacyFallRest"/>) the joints are made about the pose now, as before B345. Left kinematic:
        /// <see cref="Pose"/> lets a limp rig go. Allocates (once per fall; a pusher once per character).
        /// </summary>
        public RagdollRig(RagdollPlan plan, IReadOnlyList<Transform> bones, Transform parent, bool pusher, float mass, PhysicsMaterial? material = null,
            IReadOnlyList<Matrix4x4>? rest = null)
        {
            Plan = plan; Pusher = pusher;
            Root = new GameObject(pusher ? "R5 pusher" : "R5 ragdoll");
            Root.transform.SetParent(parent, false);
            Parts = new Part[plan.Bodies.Length];
            _ends = new Vector3[2 * Parts.Length];
            float worldSize = 0;
            for (int b = 0; b < Parts.Length; b++)
            {
                var body = plan.Bodies[b];
                ref var part = ref Parts[b];
                part.Lead = bones[body.Lead]; part.Fit = bones[body.Fit];
                part.Centre = body.Centre;
                // lane B278: an axis or centre read from a bad skin (NaN, or no length) is no rotation or place PhysX can take
                var axis = body.Axis;
                if (RagdollGuard.On && (!RagdollGuard.Finite(axis) || axis.sqrMagnitude < 1e-12f || !RagdollGuard.Finite(body.Centre)))
                {
                    Break($"body {b} (bone {(part.Lead != null ? part.Lead.name : "?")}) fitted with axis {axis} centre {body.Centre}");
                    axis = Vector3.up; part.Centre = Vector3.zero;
                }
                part.Turn = Quaternion.FromToRotation(Vector3.up, axis);
                part.Raw = part.Fit.TransformVector(axis).magnitude;
                part.Grow = Unshrink(part.Fit);
                float scale = part.Raw * part.Grow;
                if (scale < 1e-6f || float.IsNaN(scale)) scale = 1;
                worldSize = Mathf.Max(worldSize, plan.Size * scale / Mathf.Max(1e-6f, axis.magnitude));
                Place(ref part, out var position, out var rotation);
                float radius = body.Radius * scale, height = Mathf.Max(body.Height * scale, 2 * radius);
                // lane B278: a place, turn or size PhysX can't take is never given to it (the body is made at rest
                // where it is harmless, and the rig is broken: the director drops it)
                if (RagdollGuard.On)
                {
                    if (RagdollGuard.Capsule(radius, height) is { } bad) { Break($"body {b} (bone {BoneName(b)}): {bad}"); radius = 1; height = 2; }
                    if (!RagdollGuard.Place(position) || !RagdollGuard.Turn(rotation))
                    {
                        Break($"body {b} (bone {BoneName(b)}) made at {position} turned {rotation}");
                        position = Vector3.zero; rotation = Quaternion.identity;
                    }
                }
                var go = new GameObject("body " + b);
                go.transform.SetParent(Root.transform, false);
                go.transform.SetPositionAndRotation(position, rotation);
                var capsule = go.AddComponent<CapsuleCollider>();
                part.Capsule = capsule;
                capsule.direction = 1;
                capsule.radius = radius;
                capsule.height = height;
                if (material != null) capsule.sharedMaterial = material;
                var rb = go.AddComponent<Rigidbody>();
                rb.isKinematic = true;
                rb.useGravity = !pusher;
                rb.detectCollisions = false;
                rb.mass = Mathf.Max(.04f, body.Share) * mass;
                rb.interpolation = RigidbodyInterpolation.None;
                part.Body = rb; part.At = go.transform;
                part.Radius = radius; part.Half = Mathf.Max(0, height / 2 - radius);
                if (!pusher) go.AddComponent<RagdollContact>().Rig = this;
            }
            Size = RagdollGuard.Finite(worldSize) && worldSize > 0 ? worldSize : plan.Size;
            if (RagdollGuard.On && !(Size > 0 && Size <= RagdollGuard.MostSize)) Break($"its size {Size}");
            if (pusher || Broken != null) return;
            // each joint's pivot (its lead bone) in its own body's frame and in its parent body's, from the pose now: the
            // bodies are where they fall from, so the pivots meet exactly when they are let go
            int count = Parts.Length;
            var nowAt = new Vector3[count]; var nowTurn = new Quaternion[count];
            var anchor = new Vector3[count]; var connected = new Vector3[count];
            for (int b = 0; b < count; b++)
            {
                Place(ref Parts[b], out nowAt[b], out nowTurn[b]);
                int up = plan.Bodies[b].Parent;
                anchor[b] = Parts[b].At.InverseTransformPoint(Parts[b].Lead.position);
                if (up >= 0) connected[b] = Parts[up].At.InverseTransformPoint(Parts[b].Lead.position);
            }
            // lane B345: the bodies' turns at the rest pose: each joint is made with its bodies turned so (only the turns
            // count: a joint's limits are about the turn between its bodies when it is made; its pivots are fixed above)
            var restAt = new Vector3[count]; var restTurn = new Quaternion[count];
            bool hasRest = rest != null && rest.Count == bones.Count && RestPlaces(bones, rest, restAt, restTurn);
            if (!hasRest) for (int b = 0; b < count; b++) { restAt[b] = nowAt[b]; restTurn[b] = nowTurn[b]; }
            FromRest = hasRest && !LegacyFallRest;
            for (int b = 0; b < count; b++)
            {
                int up = plan.Bodies[b].Parent;
                Parts[b].RestTurn = up < 0 ? Quaternion.identity : Quaternion.Inverse(restTurn[up]) * restTurn[b];
                RestSpread = Mathf.Max(RestSpread, (restAt[b] - restAt[0]).magnitude);
            }
            if (FromRest) MoveAll(restAt, restTurn);
            Joints(plan, anchor, connected);
            if (!FromRest) return;
            MoveAll(nowAt, nowTurn);
            Widen(plan, nowTurn);
        }

        /// <summary>
        /// Lane B345: each body's place and turn with the bones in their rest pose (each bone's local pose set to
        /// <paramref name="rest"/> for the reading, then put back). False when the rest pose gives a place or turn PhysX
        /// can't take (the joints are then made about the pose now).
        /// </summary>
        private bool RestPlaces(IReadOnlyList<Transform> bones, IReadOnlyList<Matrix4x4> rest, Vector3[] at, Quaternion[] turn)
        {
            int n = bones.Count;
            var savedAt = new Vector3[n]; var savedTurn = new Quaternion[n]; var savedScale = new Vector3[n];
            for (int i = 0; i < n; i++)
            {
                bones[i].GetLocalPositionAndRotation(out savedAt[i], out savedTurn[i]);
                savedScale[i] = bones[i].localScale;
            }
            bool ok = true;
            try
            {
                for (int i = 0; i < n; i++)
                {
                    // the local rest as the bone driver keeps it (a TRS of the bone's local pose at load; a mirrored scale
                    // decomposed as StateView3D does, so its paired Scale must be applied alongside Rotation)
                    var pose = new StateView3D.Pose(rest[i]);
                    if (!pose.Solid || !RagdollGuard.Finite(pose.Position) || !RagdollGuard.Turn(pose.Rotation) || !RagdollGuard.Finite(pose.Scale)) continue;
                    bones[i].SetLocalPositionAndRotation(pose.Position, pose.Rotation);
                    bones[i].localScale = pose.Scale;
                }
                for (int b = 0; b < Parts.Length; b++)
                {
                    Place(ref Parts[b], out at[b], out turn[b]);
                    if (!RagdollGuard.Place(at[b]) || !RagdollGuard.Turn(turn[b])) ok = false;
                }
            }
            finally
            {
                for (int i = 0; i < n; i++)
                {
                    bones[i].SetLocalPositionAndRotation(savedAt[i], savedTurn[i]);
                    bones[i].localScale = savedScale[i];
                }
            }
            return ok;
        }

        /// <summary>Puts every (kinematic) body at <paramref name="at"/> and <paramref name="turn"/>, its transform and PhysX's.</summary>
        private void MoveAll(Vector3[] at, Quaternion[] turn)
        {
            for (int b = 0; b < Parts.Length; b++)
            {
                Parts[b].At.SetPositionAndRotation(at[b], turn[b]);
                Parts[b].Body.position = at[b]; Parts[b].Body.rotation = turn[b];
            }
        }

        /// <summary>
        /// Lane B345: a joint the pose now (<paramref name="turn"/>) bends further from the rest pose than its limits starts
        /// with them widened to hold it (plus a margin); <see cref="Ease"/> brings them to the plan's. Swing and twist are
        /// widened independently about the joint's own axis (matching <see cref="Over"/> and PhysX's limits), so a pure
        /// swing bend (a kneel or crouch) never widens twist.
        /// </summary>
        private void Widen(RagdollPlan plan, Quaternion[] turn)
        {
            for (int b = 0; b < Parts.Length; b++)
            {
                ref var part = ref Parts[b];
                var body = plan.Bodies[b];
                if (part.Joint == null || body.Parent < 0) continue;
                var delta = Quaternion.Inverse(part.RestTurn) * (Quaternion.Inverse(turn[body.Parent]) * turn[b]);
                SwingTwist(delta, part.Joint.axis, out float swing, out float twist);
                if (!RagdollGuard.Finite(swing)) swing = 0;
                if (!RagdollGuard.Finite(twist)) twist = 0;
                part.SwingFrom = swing > body.Swing ? Mathf.Min(swing + EaseMargin, WidestLimit) : body.Swing;
                part.TwistFrom = twist > body.Twist ? Mathf.Min(twist + EaseMargin, WidestLimit) : body.Twist;
                if (part.SwingFrom > body.Swing || part.TwistFrom > body.Twist)
                {
                    Limits(part.Joint, part.SwingFrom, part.TwistFrom);
                    _easeLeft = EaseTime;
                }
            }
        }

        private static void Limits(ConfigurableJoint joint, float swing, float twist)
        {
            joint.lowAngularXLimit = new SoftJointLimit { limit = -twist };
            joint.highAngularXLimit = new SoftJointLimit { limit = twist };
            joint.angularYLimit = joint.angularZLimit = new SoftJointLimit { limit = swing };
        }

        /// <summary>Lane B345: whether the joints' limits are still easing from the fall pose's to the plan's.</summary>
        public bool Easing => _easeLeft > 0;

        /// <summary>
        /// Lane B345, before each physics step of <paramref name="seconds"/>: the joints' limits from what the fall pose
        /// needed towards the plan's, smoothly, over <see cref="EaseTime"/>. No allocation; nothing once eased.
        /// </summary>
        public void Ease(float seconds)
        {
            if (_easeLeft <= 0 || Broken != null) return;
            _easeLeft = Mathf.Max(0, _easeLeft - seconds);
            float k = RagdollReturn.Smooth(1 - _easeLeft / EaseTime);
            for (int b = 0; b < Parts.Length; b++)
            {
                ref var part = ref Parts[b];
                var body = Plan.Bodies[b];
                if (part.Joint == null || part.SwingFrom <= body.Swing && part.TwistFrom <= body.Twist) continue;
                Limits(part.Joint, Mathf.Lerp(part.SwingFrom, body.Swing, k), Mathf.Lerp(part.TwistFrom, body.Twist, k));
                if (part.Body.IsSleeping()) part.Body.WakeUp();
                if (body.Parent >= 0 && Parts[body.Parent].Body.IsSleeping()) Parts[body.Parent].Body.WakeUp();
            }
        }

        /// <summary>
        /// Lane B345: what the body moves through. Under water its bodies have no weight of their own (the director holds
        /// them at a hover height) and the water's drag; in air, gravity and the light drag R5 gave them.
        /// </summary>
        public void SetMedium(in RagdollMedium medium)
        {
            Medium = medium;
            if (Pusher) return;
            for (int b = 0; b < Parts.Length; b++)
            {
                var rb = Parts[b].Body;
                rb.useGravity = !medium.Water;
                rb.linearDamping = medium.LinearDamping;
                rb.angularDamping = medium.AngularDamping;
            }
        }

        /// <summary>
        /// Lane B345, for the checks: how far the joints bend from the rest pose, in degrees: the mean over every joint, the
        /// most at a trunk joint and the most at any. A body lying straight reads little; one that stayed curled, a lot.
        /// </summary>
        public void Bend(out float mean, out float trunk, out float most)
        {
            mean = trunk = most = 0;
            int joints = 0;
            for (int b = 0; b < Parts.Length; b++)
            {
                int up = Plan.Bodies[b].Parent;
                if (up < 0) continue;
                float a = Quaternion.Angle(Parts[b].RestTurn, Quaternion.Inverse(Parts[up].Body.rotation) * Parts[b].Body.rotation);
                mean += a; joints++;
                most = Mathf.Max(most, a);
                if (Plan.Bodies[b].Joint == RagdollJoint.Trunk) trunk = Mathf.Max(trunk, a);
            }
            if (joints > 0) mean /= joints;
        }

        /// <summary>
        /// Lane B345, the low-HP pose rule: how far past its own limits about the rest pose the most bent joint is, in
        /// degrees (0: every joint within them). The turn from the rest pose is split as the joint limits it: a twist about
        /// the joint's own axis (along the limb) against its twist limit, and the swing that is left against its swing
        /// limit; the larger overshoot counts. A body that unfolded reads about 0 (the solver gives a few degrees); one held
        /// in the pose it fell in (a kneel, a curl) reads tens. <paramref name="worst"/> is that joint's body (-1: none past).
        /// </summary>
        public float Over(out int worst)
        {
            float most = 0; worst = -1;
            for (int b = 0; b < Parts.Length; b++)
            {
                int up = Plan.Bodies[b].Parent;
                if (up < 0) continue;
                // the turn from the rest pose, in the body's own frame (where the joint's axis is given)
                var turn = Quaternion.Inverse(Parts[b].RestTurn) * (Quaternion.Inverse(Parts[up].Body.rotation) * Parts[b].Body.rotation);
                var axis = Parts[b].Joint != null ? Parts[b].Joint!.axis : Vector3.up;
                SwingTwist(turn, axis, out float swing, out float twist);
                float over = Mathf.Max(swing - Plan.Bodies[b].Swing, twist - Plan.Bodies[b].Twist);
                if (over > most) { most = over; worst = b; }
            }
            return most;
        }

        /// <summary>
        /// Lane B345: <paramref name="turn"/> split into a twist about <paramref name="axis"/> and the swing left
        /// (turn = swing · twist), each as an angle in degrees (0..180).
        /// </summary>
        internal static void SwingTwist(Quaternion turn, Vector3 axis, out float swing, out float twist)
        {
            if (turn.w < 0) turn = new Quaternion(-turn.x, -turn.y, -turn.z, -turn.w);
            var n = axis.sqrMagnitude > 1e-12f ? axis.normalized : Vector3.up;
            float along = turn.x * n.x + turn.y * n.y + turn.z * n.z;
            twist = 2 * Mathf.Atan2(Mathf.Abs(along), turn.w) * Mathf.Rad2Deg;
            // the swing left once the twist (w, along·n, normalised) is taken out has scalar part |(w, along)|
            float len = Mathf.Sqrt(turn.w * turn.w + along * along);
            swing = 2 * Mathf.Acos(Mathf.Clamp01(len)) * Mathf.Rad2Deg;
        }

        /// <summary>The name of body <paramref name="b"/>'s lead bone (for the checks' lines).</summary>
        public string PartName(int b) => b >= 0 && b < Parts.Length ? BoneName(b) : "-";

        /// <summary>Lane B345, for the checks: the farthest body from the first now, as a share of <see cref="RestSpread"/> (1: lying as long as at rest).</summary>
        public float Spread()
        {
            float most = 0;
            for (int b = 1; b < Parts.Length; b++) most = Mathf.Max(most, (Parts[b].Body.position - Parts[0].Body.position).magnitude);
            return RestSpread > 1e-4f ? most / RestSpread : 1;
        }

        private void Joints(RagdollPlan plan, Vector3[] anchors, Vector3[] connected)
        {
            for (int b = 0; b < Parts.Length; b++)
            {
                var rb = Parts[b].Body;
                rb.linearDamping = .3f; rb.angularDamping = 2f;
                rb.maxAngularVelocity = 14;
                rb.maxLinearVelocity = 9 * Size;
                rb.maxDepenetrationVelocity = 2.5f * Size;
                rb.solverIterations = 12; rb.solverVelocityIterations = 4;
                // the stock sleep threshold is for bodies a metre across; these are in the game's units
                rb.sleepThreshold = .004f * Size * Size;
                // a character's own bodies pass through each other: the capsules are a rough fit, and the joints
                // keep the limbs in place
                for (int o = 0; o < b; o++) Physics.IgnoreCollision(Parts[b].Capsule, Parts[o].Capsule);
            }
            for (int b = 0; b < Parts.Length; b++)
            {
                var body = plan.Bodies[b];
                if (body.Parent < 0) continue;
                var at = Parts[b].At;
                var joint = at.gameObject.AddComponent<ConfigurableJoint>();
                Parts[b].Joint = joint;
                joint.anchor = anchors[b];
                // the twist axis runs along the limb: from where it hangs to its middle
                var along = -joint.anchor;
                joint.axis = along.sqrMagnitude > 1e-6f * Size * Size ? along.normalized : Vector3.up;
                joint.secondaryAxis = Mathf.Abs(Vector3.Dot(joint.axis, Vector3.right)) < .9f ? Vector3.right : Vector3.forward;
                // lane B345: the pivot in the parent body's frame, from the pose it falls in (the joint may be made with the
                // bodies turned to the rest pose, where Unity would work out another)
                joint.autoConfigureConnectedAnchor = false;
                joint.connectedBody = Parts[body.Parent].Body;
                joint.connectedAnchor = connected[b];
                joint.xMotion = joint.yMotion = joint.zMotion = ConfigurableJointMotion.Locked;
                joint.angularXMotion = joint.angularYMotion = joint.angularZMotion = ConfigurableJointMotion.Limited;
                Limits(joint, body.Swing, body.Twist);
                joint.enableCollision = false;
                joint.enablePreprocessing = false;
                // a joint pulled well apart is put back: no stretched limbs (only then: projection is not physical, and a
                // tight one moves bodies every step and never lets the body rest)
                joint.projectionMode = JointProjectionMode.PositionAndRotation;
                joint.projectionDistance = .06f * Size;
                joint.projectionAngle = 25;
            }
        }

        /// <summary>
        /// Lane B482 review: how much a collapsed hidden part shrank <paramref name="fit"/> (1 when nothing above it is
        /// collapsed). A bone shrunk to <see cref="StateView3D.BoneDriver.HiddenScale"/> (a swap's hidden forearm, a game
        /// element hidden by a zero matrix) and the bones under it still fall with their body's own size and centre, not a
        /// capsule of no size that refuses the whole rig. Only the capsule: the bone stays collapsed (what hides it).
        /// No allocation.
        /// </summary>
        internal static float Unshrink(Transform fit)
        {
            float grow = 1;
            for (var t = fit; t != null; t = t.parent)
            {
                var s = t.localScale;
                float most = Mathf.Max(Mathf.Abs(s.x), Mathf.Max(Mathf.Abs(s.y), Mathf.Abs(s.z)));
                if (most > 0 && most <= 1.5f * StateView3D.BoneDriver.HiddenScale) grow /= most;
            }
            return grow;
        }

        /// <summary>
        /// Where a body is when its capsule's bone is where it is now. Lane B488: <see cref="Unshrink"/> walks the bone's
        /// whole chain, a dozen reads a bone, and a pusher follows every update; it is read again only when the bone's size in
        /// the world changes (a collapse, its undoing, a rescale: <see cref="Part.Raw"/>), so the same place comes from three
        /// reads. (The rest pose in <see cref="RestPlaces"/> undoes the collapse for its reading: another size, read again.)
        /// </summary>
        private static void Place(ref Part part, out Vector3 position, out Quaternion rotation)
        {
            var fit = part.Fit;
            float raw = fit.TransformVector(part.Turn * Vector3.up).magnitude;
            if (Mathf.Abs(raw - part.Raw) > 1e-3f * part.Raw) { part.Raw = raw; part.Grow = Unshrink(fit); }
            position = fit.TransformPoint(part.Centre * part.Grow);
            rotation = fit.rotation * part.Turn;
        }

        /// <summary>The bodies' places for the pose the bones are in now, into <paramref name="position"/> and <paramref name="rotation"/>.</summary>
        public void Sample(Vector3[] position, Quaternion[] rotation)
        {
            for (int b = 0; b < Parts.Length; b++) Place(ref Parts[b], out position[b], out rotation[b]);
        }

        /// <summary>
        /// Lets a limp rig go from the pose the bones are in now. <paramref name="before"/> and
        /// <paramref name="beforeTurn"/> are the bodies' places <paramref name="seconds"/> of game time earlier
        /// (<see cref="Sample"/>): what the body was doing carries on, no faster than <paramref name="fastest"/>.
        /// </summary>
        public void Pose(Vector3[] before, Quaternion[] beforeTurn, float seconds, float fastest)
        {
            if (Broken != null) return;
            for (int b = 0; b < Parts.Length; b++)
            {
                if (!Check(b, Placed(b, out var r), r, "posed")) return;
            }
            for (int b = 0; b < Parts.Length; b++)
            {
                ref var part = ref Parts[b];
                Place(ref part, out var position, out var rotation);
                part.LeadAt = Quaternion.Inverse(rotation) * (part.Lead.position - position);
                part.LeadTurn = Quaternion.Inverse(rotation) * part.Lead.rotation;
                part.Was = part.Now = part.Target = position; part.WasTurn = part.NowTurn = part.TargetTurn = rotation;
                part.At.SetPositionAndRotation(position, rotation);
                var rb = part.Body;
                rb.position = position; rb.rotation = rotation;
                rb.detectCollisions = true;
                if (Pusher) continue;
                rb.isKinematic = false;
                var velocity = Vector3.zero;
                var spin = Vector3.zero;
                if (seconds > 1e-3f)
                {
                    velocity = Vector3.ClampMagnitude((position - before[b]) / seconds, fastest);
                    (rotation * Quaternion.Inverse(beforeTurn[b])).ToAngleAxis(out float degrees, out var axis);
                    if (degrees > 180) degrees -= 360;
                    if (!float.IsNaN(axis.x) && !float.IsInfinity(axis.x)) spin = Vector3.ClampMagnitude(axis * (degrees * Mathf.Deg2Rad / seconds), 8);
                }
                if (RagdollGuard.On) { velocity = RagdollGuard.SafeSpeed(velocity, RagdollGuard.MostSpeed); spin = RagdollGuard.SafeSpeed(spin, RagdollGuard.MostSpin); }
                rb.linearVelocity = velocity; rb.angularVelocity = spin;
                rb.WakeUp();
            }
            Awake = true;
        }

        /// <summary>A pusher's bodies are moved to where the bones are now, <paramref name="share"/> of the way from where they were moved to last.</summary>
        public void Follow(bool first, float share)
        {
            if (Broken != null) return;
            if (first)
            {
                // the game's pose this update: every body's place read and checked before any is moved (a model scaled to nothing
                // or a bone the game left unset gives no rotation; lane B278). Lane B488: read once a part (it was twice)
                for (int b = 0; b < Parts.Length; b++)
                {
                    ref var part = ref Parts[b];
                    Place(ref part, out var position, out var rotation);
                    if (!Check(b, position, rotation, "following the game's pose")) return;
                    part.Now = position; part.NowTurn = rotation;
                }
            }
            for (int b = 0; b < Parts.Length; b++)
            {
                ref var part = ref Parts[b];
                if (first) { part.Was = part.Target; part.WasTurn = part.TargetTurn; }
                part.Target = Vector3.Lerp(part.Was, part.Now, share);
                part.TargetTurn = Quaternion.Slerp(part.WasTurn, part.NowTurn, share);
                part.Body.MovePosition(part.Target); part.Body.MoveRotation(part.TargetTurn);
            }
        }

        /// <summary>Where body <paramref name="b"/> is for the pose the bones are in now (for the checks).</summary>
        private Vector3 Placed(int b, out Quaternion rotation) { Place(ref Parts[b], out var position, out rotation); return position; }

        /// <summary>
        /// Lane B488: a pusher in reach is put where it was last moved to, with no step between. One that followed its bones
        /// while nothing was simulated (every body asleep and swaying) is not swept across the field to them in the step after.
        /// </summary>
        public void Snap()
        {
            if (!Pusher || !Awake || Broken != null) return;
            for (int b = 0; b < Parts.Length; b++)
            {
                ref var part = ref Parts[b];
                part.Body.position = part.Target; part.Body.rotation = part.TargetTurn;
            }
        }

        /// <summary>A pusher that is out of reach takes no part; one that comes into reach starts where its bones are.</summary>
        public void Reach(bool on)
        {
            if (on == Awake) return;
            if (on && Broken != null) return;
            if (on) for (int b = 0; b < Parts.Length; b++) if (!Check(b, Placed(b, out var r), r, "coming into reach")) return;
            // a parked pusher comes back into the physics scene (its bodies are placed below, before any step)
            if (on && !Root.activeSelf) Root.SetActive(true);
            Awake = on;
            for (int b = 0; b < Parts.Length; b++)
            {
                ref var part = ref Parts[b];
                if (on)
                {
                    Place(ref part, out var now, out var nowTurn);
                    part.Now = now; part.NowTurn = nowTurn;
                    part.Was = part.Target = part.Now; part.WasTurn = part.TargetTurn = part.NowTurn;
                    part.Body.position = part.Now; part.Body.rotation = part.NowTurn;
                }
                part.Body.detectCollisions = on;
            }
        }

        /// <summary>
        /// After the steps of one game update: where the bodies were is kept, and where they are now is read. A body asleep
        /// and swaying (lane B488) has not moved: nothing is read for it.
        /// </summary>
        public void Stepped()
        {
            if (Broken != null || Sway.Asleep) return;
            for (int b = 0; b < Parts.Length; b++)
            {
                ref var part = ref Parts[b];
                part.Was = part.Now; part.WasTurn = part.NowTurn;
                part.Now = part.Body.position; part.NowTurn = part.Body.rotation;
            }
        }

        /// <summary>
        /// A game update that carried no step: the bodies hold where they are (no replay of the last update's way), and so
        /// does a sleeping body's sway (lane B488).
        /// </summary>
        public void Held()
        {
            if (Sway.Asleep) { Sway.WasOffset = Sway.Offset; Sway.WasTurn = Sway.Turn; return; }
            for (int b = 0; b < Parts.Length; b++) { ref var part = ref Parts[b]; part.Was = part.Now; part.WasTurn = part.NowTurn; }
        }

        /// <summary>
        /// Lane B488: a game update that carries steps begins. A body asleep and swaying starts it from where it was drawn at
        /// the end of the update before (the drawing goes from one to the other between the game's updates, as for any body).
        /// Nothing for a body awake.
        /// </summary>
        internal void Begin()
        {
            if (!Sway.Asleep) return;
            Sway.WasOffset = Sway.Offset; Sway.WasTurn = Sway.Turn;
        }

        /// <summary>Puts the model's bones where the bodies are, <paramref name="alpha"/> of the way from the update before to the newest.</summary>
        public void Write(float alpha)
        {
            // lane B488: a body asleep and swaying is drawn moved and turned about the hips with its sway
            bool swaying = Sway.Asleep;
            var offset = swaying ? Vector3.Lerp(Sway.WasOffset, Sway.Offset, alpha) : Vector3.zero;
            var sway = swaying ? Quaternion.Slerp(Sway.WasTurn, Sway.Turn, alpha) : Quaternion.identity;
            var pivot = Sway.Pivot;
            for (int b = 0; b < Parts.Length; b++)
            {
                ref var part = ref Parts[b];
                var rotation = Quaternion.Slerp(part.WasTurn, part.NowTurn, alpha);
                var position = Vector3.Lerp(part.Was, part.Now, alpha);
                // lane B488: the root turns with the sway; the rest of the body keeps its pose and goes with the hips
                if (swaying && b == 0) { rotation = sway * rotation; position = pivot + offset + sway * (position - pivot); }
                else if (swaying) position += offset;
                part.Lead.SetPositionAndRotation(position + rotation * part.LeadAt, rotation * part.LeadTurn);
            }
        }

        /// <summary>Where body <paramref name="b"/> is drawn now (the newest pose; a sleeping body's with its sway, lane B488).</summary>
        internal void Drawn(int b, out Vector3 position, out Quaternion rotation)
        {
            ref var part = ref Parts[b];
            rotation = part.NowTurn; position = part.Now;
            if (Sway.Asleep) Sway.Place(b == 0, position, rotation, out position, out rotation);
        }

        /// <summary>Lane B488: where the hips are now: where a body asleep and swaying is drawn, else where its body is.</summary>
        public Vector3 HipsNow => Sway.Asleep ? Sway.Pivot + Sway.Offset : Parts[0].Body.position;

        /// <summary>The first body's place as drawn (the hips, or what the model has for them).</summary>
        public Vector3 Hips(float alpha)
        {
            var position = Vector3.Lerp(Parts[0].Was, Parts[0].Now, alpha);
            if (!Sway.Asleep) return position;
            var turn = Quaternion.Slerp(Sway.WasTurn, Sway.Turn, alpha);
            var offset = Vector3.Lerp(Sway.WasOffset, Sway.Offset, alpha);
            return Sway.Pivot + offset + turn * (position - Sway.Pivot);
        }

        /// <summary>The fastest any body moves, in units a second (a body asleep and swaying: as fast as its sway carries it).</summary>
        public float Fastest()
        {
            if (Sway.Asleep) return Sway.Speed.magnitude;
            float most = 0;
            for (int b = 0; b < Parts.Length; b++) most = Mathf.Max(most, Parts[b].Body.linearVelocity.magnitude);
            return most;
        }

        // ---- lane B488: asleep where it floats, swaying in the current ---------------------------------------------------

        /// <summary>
        /// Lane B488: the body falls asleep where it is, to be drawn swaying (<see cref="Sway"/>): every body is put to sleep
        /// where it is (its pose is kept: nothing moves it) and the sway starts from what the hips were doing.
        /// </summary>
        internal void Sleep()
        {
            if (Pusher || Broken != null || Parts.Length == 0) return;
            var hips = Parts[0].Body;
            Sway.Asleep = true;
            Sway.Pivot = hips.position;
            Sway.Offset = Sway.WasOffset = Vector3.zero;
            Sway.Turn = Sway.WasTurn = Quaternion.identity;
            Sway.Speed = hips.linearVelocity;
            Sway.Spin = hips.angularVelocity;
             Sway.Share = TurnShare;
            for (int b = 0; b < Parts.Length; b++)
            {
                ref var part = ref Parts[b];
                part.Was = part.Now = part.Body.position;
                part.WasTurn = part.NowTurn = part.Body.rotation;
                part.Body.Sleep();
            }
        }

        /// <summary>
        /// Lane B488: the body wakes where it is drawn. Every body is put at its pose's place under the sway, turned with it,
        /// moving as the sway moved (its spin about the drawn hips), and woken; the sway is given up. Nothing is moved unless
        /// every place is one PhysX can take (else the rig breaks, as after a bad step).
        /// </summary>
        internal void Rouse()
        {
            if (!Sway.Asleep) return;
            var sway = Sway;
            Sway = default;
            if (Broken != null) return;
            for (int b = 0; b < Parts.Length; b++)
            {
                ref var part = ref Parts[b];
                sway.Place(b == 0, part.Body.position, part.Body.rotation, out var at, out var turn);
                if (!Check(b, at, turn, WokenFromItsSway)) return;
                part.Now = at; part.NowTurn = turn;
            }
            for (int b = 0; b < Parts.Length; b++)
            {
                ref var part = ref Parts[b];
                var rb = part.Body;
                part.Was = part.Now; part.WasTurn = part.NowTurn;
                rb.position = part.Now; rb.rotation = part.NowTurn;
                // lane B488: every body goes with the hips; the root alone spins, as it alone turned
                rb.linearVelocity = sway.Speed;
                rb.angularVelocity = b == 0 ? sway.Spin : Vector3.zero;
                rb.WakeUp();
            }
        }

        /// <summary>
        /// Lane B488, after a physics step: a body that was asleep and no part of it is any more was woken by PhysX
        /// (something touched it in the step). It is put where it was drawn, keeping the motion the step gave it, and the
        /// sway is given up.
        /// </summary>
        internal void Roused()
        {
            if (!Sway.Asleep || Parts.Length == 0) return;
            bool woken = false;
            for (int b = 0; b < Parts.Length && !woken; b++) woken = !Parts[b].Body.IsSleeping();
            if (!woken) return;
            var sway = Sway;
            Sway = default;
            if (Broken != null) return;
            for (int b = 0; b < Parts.Length; b++)
            {
                ref var part = ref Parts[b];
                var rb = part.Body;
                sway.Place(b == 0, rb.position, rb.rotation, out var at, out var turn);
                if (!Check(b, at, turn, WokenByATouch)) return;
                rb.position = at; rb.rotation = turn;
                part.Was = part.Now = at; part.WasTurn = part.NowTurn = turn;
            }
        }

        // ---- lane B488: the root's share of a free root's turn, and where its joints hold it --------------------------------

       /// <summary>
        /// Lane B488: how much of a free root's turn the root shows while the body is drawn swaying (<see cref="RagdollSway.Share"/>):
        /// <see cref="RagdollSway.TurnShare"/>, the test humanoid's, the same for every rig. Read per rig it followed the simulated
        /// root no better: fitted to the float, three of the game's bodies gave 0.00, 1.00 and 1.00 (their limbs' own spin), and by
        /// their own inertia (<see cref="TurnShareOfRoot"/>) 0.31, 0.46 and 1.16, with their roots 8.0, 3.1 and 26.4 degrees from
        /// the simulated ones, sample by sample (RagdollSelfTest, --ragdoll-sway=sim).
        /// </summary>
        internal float TurnShare { get; private set; } = RagdollSway.TurnShare;

        /// <summary>The most bodies <see cref="TurnShareOfRoot"/> reads for (its work is on the stack).</summary>
        private const int TurnMost = 32;

       /// <summary>
        /// Lane B488, the self-test's comparison only (<c>--ragdoll-sway=sim</c>'s shadow sways): the share of a free root's turn
        /// the root shows with the rest of the body hanging from it, by its own inertia: every child added where it hangs from its
        /// parent (J A^-1 J^T at the joint, inverted, J^T K J into the parent's), the mean of the root's answers to a turn about
        /// each axis. On the test humanoid 0.30 (its simulated root's spin path 0.29 of a free body's); on three of the game's
        /// bodies 0.31, 0.46 and 1.16 in one pose and 0.89, 0.46 and 0.47 in another: not what their roots answer (<see cref="TurnShare"/>).
        /// <see cref="RagdollSway.TurnShare"/> for a body alone or broken, past <see cref="TurnMost"/> bodies, with nothing hanging from
        /// its root, or where the answer is not a number in (0, 1.5]. Nothing on the heap.
        /// </summary>
        internal float TurnShareOfRoot()
        {
            int n = Parts.Length;
            if (n < 2 || n > TurnMost || Broken != null || Plan.Bodies.Length < n) return RagdollSway.TurnShare;
            System.Span<double> body = stackalloc double[n * 36], centre = stackalloc double[n * 3], own = stackalloc double[9], k = stackalloc double[9];
            for (int b = 0; b < n; b++)
            {
                var rb = Parts[b].Body;
                if (rb == null) return RagdollSway.TurnShare;
                var c = rb.worldCenterOfMass;
                centre[3 * b] = c.x; centre[3 * b + 1] = c.y; centre[3 * b + 2] = c.z;
                body[36 * b] = body[36 * b + 7] = body[36 * b + 14] = rb.mass;
                // its inertia about its centre, as it is turned (the tensor about its own axes)
                var toWorld = rb.rotation * rb.inertiaTensorRotation;
                var x = toWorld * Vector3.right; var y = toWorld * Vector3.up; var z = toWorld * Vector3.forward;
                var along = rb.inertiaTensor;
                body[36 * b + 21] = Vector3.Dot(Vector3.Scale(x, along), x);
                body[36 * b + 22] = Vector3.Dot(Vector3.Scale(x, along), y);
                body[36 * b + 23] = Vector3.Dot(Vector3.Scale(x, along), z);
                body[36 * b + 27] = body[36 * b + 22];
                body[36 * b + 28] = Vector3.Dot(Vector3.Scale(y, along), y);
                body[36 * b + 29] = Vector3.Dot(Vector3.Scale(y, along), z);
                body[36 * b + 33] = body[36 * b + 23];
                body[36 * b + 34] = body[36 * b + 29];
                body[36 * b + 35] = Vector3.Dot(Vector3.Scale(z, along), z);
            }
            for (int r = 0; r < 3; r++)
                for (int c = 0; c < 3; c++) own[3 * r + c] = body[21 + 6 * r + c];   // the root's own, before anything is added
            int joined = 0;
            System.Span<double> turn = stackalloc double[9], hang = stackalloc double[9], turned = stackalloc double[9];
            for (int b = n - 1; b > 0; b--)
            {
                int p = Plan.Bodies[b].Parent;
                if (p < 0 || p >= b || Parts[b].Joint == null) continue;
                // where it hangs from its parent, from each of their centres
                var at = Parts[b].At.TransformPoint(Parts[b].Joint!.anchor);
                float dx = at.x - (float)centre[3 * b], dy = at.y - (float)centre[3 * b + 1], dz = at.z - (float)centre[3 * b + 2];
                float rx = at.x - (float)centre[3 * p], ry = at.y - (float)centre[3 * p + 1], rz = at.z - (float)centre[3 * p + 2];
                System.Span<double> child = body.Slice(36 * b, 36), parent = body.Slice(36 * p, 36);
                TurnInvert(child);
                // what it takes to move the child at that point, J A⁻¹ Jᵀ for J = (1, −[d]×), and its inverse
                TurnMinusCross(dx, dy, dz, turn);
                for (int i = 0; i < 3; i++)
                    for (int j = 0; j < 3; j++)
                    {
                        double sum = child[6 * i + j];
                        for (int q = 0; q < 3; q++)
                        {
                            double row = turn[3 * i + q];
                            sum += child[6 * i + q + 3] * -turn[3 * q + j] + row * child[6 * q + 18 + j];
                            for (int l = 0; l < 3; l++) sum += row * child[6 * q + l + 21] * turn[3 * j + l];
                        }
                        k[3 * i + j] = sum;
                    }
                TurnInvert3(k);
                // what the child so hung adds to its parent's, Jᵀ K J for J = (1, −[r]×)
                TurnMinusCross(rx, ry, rz, hang);
                for (int i = 0; i < 3; i++)
                    for (int j = 0; j < 3; j++)
                    {
                        double sum = 0;
                        for (int q = 0; q < 3; q++) sum += k[3 * i + q] * hang[3 * q + j];
                        turned[3 * i + j] = sum;
                    }
                for (int i = 0; i < 3; i++)
                    for (int j = 0; j < 3; j++)
                    {
                        double sum = 0;
                        for (int q = 0; q < 3; q++) sum += hang[3 * q + i] * turned[3 * q + j];
                        parent[6 * i + j] += k[3 * i + j];
                        parent[6 * i + j + 3] += turned[3 * i + j];
                        parent[6 * i + 18 + j] += turned[3 * j + i];
                        parent[6 * i + 21 + j] += sum;
                    }
                joined++;
            }
            if (joined == 0) return RagdollSway.TurnShare;
            System.Span<double> root = body.Slice(0, 36);
            TurnInvert(root);
            double share = 0;
            for (int c = 0; c < 3; c++)
            {
                // a turn that would turn the free root by one about axis c (its own inertia times it), and what the root answers
                double answer = 0;
                for (int r = 0; r < 3; r++)
                {
                    double sum = 0;
                    for (int q = 0; q < 3; q++) sum += root[21 + 6 * r + q] * own[3 * q + c];
                    if (r == c) answer = sum;
                }
                share += answer;
            }
            share /= 3;
            return share > 0 && share <= 1.5 ? (float)share : RagdollSway.TurnShare;
        }

        /// <summary>The matrix −[d]× for d = (x, y, z): beside the identity, what takes a point d from a body's centre to its velocity.</summary>
        private static void TurnMinusCross(float x, float y, float z, System.Span<double> m)
        {
            m[0] = 0; m[1] = z; m[2] = -y;
            m[3] = -z; m[4] = 0; m[5] = x;
            m[6] = y; m[7] = -x; m[8] = 0;
        }

        /// <summary>A six by six matrix (row by row in a block of 36), inverted in place.</summary>
        private static void TurnInvert(System.Span<double> a)
        {
            System.Span<double> m = stackalloc double[72];
            for (int i = 0; i < 6; i++)
            {
                for (int j = 0; j < 6; j++) m[12 * i + j] = a[6 * i + j];
                m[12 * i + 6 + i] = 1;
            }
            for (int c = 0; c < 6; c++)
            {
                int best = c;
                for (int r = c + 1; r < 6; r++) if (System.Math.Abs(m[12 * r + c]) > System.Math.Abs(m[12 * best + c])) best = r;
                if (best != c)
                    for (int j = 0; j < 12; j++) { var t = m[12 * c + j]; m[12 * c + j] = m[12 * best + j]; m[12 * best + j] = t; }
                double pivot = m[12 * c + c];
                if (pivot == 0) pivot = 1e-30;   // a body without inertia: the answer will not be a share, and is not kept
                for (int j = 0; j < 12; j++) m[12 * c + j] /= pivot;
                for (int r = 0; r < 6; r++)
                {
                    if (r == c) continue;
                    double factor = m[12 * r + c];
                    if (factor == 0) continue;
                    for (int j = 0; j < 12; j++) m[12 * r + j] -= factor * m[12 * c + j];
                }
            }
            for (int i = 0; i < 6; i++)
                for (int j = 0; j < 6; j++) a[6 * i + j] = m[12 * i + 6 + j];
        }

        /// <summary>A three by three matrix (row by row), inverted in place.</summary>
        private static void TurnInvert3(System.Span<double> a)
        {
            double det = a[0] * (a[4] * a[8] - a[5] * a[7]) - a[1] * (a[3] * a[8] - a[5] * a[6]) + a[2] * (a[3] * a[7] - a[4] * a[6]);
            if (det == 0) det = 1e-30;
            double a0 = a[0], a1 = a[1], a2 = a[2], a3 = a[3], a4 = a[4], a7 = a[7];
            a[0] = (a4 * a[8] - a[5] * a7) / det;
            a[1] = (a2 * a7 - a1 * a[8]) / det;
            a[2] = (a1 * a[5] - a2 * a4) / det;
            a[3] = (a[5] * a[6] - a3 * a[8]) / det;
            a[4] = (a0 * a[8] - a2 * a[6]) / det;
            a[5] = (a2 * a3 - a0 * a[5]) / det;
            a[6] = (a3 * a7 - a4 * a[6]) / det;
            a[7] = (a1 * a[6] - a0 * a7) / det;
            a[8] = (a0 * a4 - a1 * a3) / det;
        }

         // ---- lane B488, --ragdoll-sway=sim only: the sways the body would be drawn by, beside the simulated body -----------------

        /// <summary>
        /// Lane B488, the self-test's comparison only (<c>--ragdoll-sway=sim</c>): <see cref="Shadows"/> sways the body would be
        /// drawn by had it fallen asleep, beside the body as it is simulated, each from the step it would have slept in: by the
        /// share its own inertia gives (<see cref="TurnShareOfRoot"/>) at 0.28 (<see cref="RagdollSway.TurnShare"/>) and at 0.6.
        /// Nothing in the game makes them.
        /// </summary>
        internal const int Shadows = 3;
        internal RagdollSway[] Shadow = System.Array.Empty<RagdollSway>();
        private Quaternion[]? _shadowTurns;
        private Vector3 _shadowAt;

        /// <summary>Lane B488: whether they have begun (only under <c>--ragdoll-sway=sim</c>).</summary>
        internal bool ShadowOn => Shadow.Length > 0;

        /// <summary>Lane B488: where the <paramref name="one"/>-th of them draws the root: turned, and placed.</summary>
        internal Quaternion ShadowRoot(int one) => Shadow[one].Turn * _shadowTurns![0];

        internal Vector3 ShadowHips(int one)
        {
            var sway = Shadow[one];
            return sway.Pivot + sway.Offset + sway.Turn * (_shadowAt - sway.Pivot);
        }

        /// <summary>Lane B488, <c>--ragdoll-sway=sim</c> only: they begin where the body is, as <see cref="Sleep"/> would begin its own.</summary>
        internal void ShadowStart()
        {
            var hips = Parts[0].Body;
            float own = TurnShareOfRoot();
            Shadow = new RagdollSway[Shadows];
            for (int one = 0; one < Shadow.Length; one++)
                Shadow[one] = new RagdollSway { Asleep = true, Pivot = hips.position, Speed = hips.linearVelocity, Spin = hips.angularVelocity, Turn = Quaternion.identity,
                    Share = one == 0 ? own : one == 1 ? RagdollSway.TurnShare : .6f };
            _shadowAt = hips.position;
            if (_shadowTurns == null || _shadowTurns.Length != Parts.Length) _shadowTurns = new Quaternion[Parts.Length];
            for (int b = 0; b < Parts.Length; b++) _shadowTurns[b] = Parts[b].Body.rotation;
        }

        /// <summary>Lane B488: one step of each, under the water as it would find the hips.</summary>
        internal void ShadowStep(RagdollBody body, in RagdollMedium medium, float floor, double clock, RagdollWaves? waves, double now)
        {
            for (int one = 0; one < Shadow.Length; one++)
            {
                var sway = Shadow[one];
                var hips = ShadowHips(one);
                if (RagdollDirector.Forces(body, this, in medium, hips.y - floor, sway.Speed.y, hips, clock, waves, now, out var push, out var tumble))
                {
                    sway.Advance(in medium, push, tumble, Size);
                    sway.Turn = Held(sway.Turn, _shadowTurns![0], _shadowTurns);
                }
                Shadow[one] = sway;
            }
        }

        /// <summary>
        /// Lane B488: one step of the sway, then the root's turn is held where its joints hold the simulated root: from the rest
        /// pose, as it stood when the body fell asleep, no further than each joint's swing and twist (<see cref="Within"/>). The
        /// sway's spin is left as it is: it is what the root would have, and wakes with. No allocation.
        /// </summary>
        internal void Swayed(in RagdollMedium medium, Vector3 push, Vector3 tumble)
        {
            Sway.Advance(in medium, push, tumble, Size);
            Sway.Turn = Held(Sway.Turn, Parts[0].NowTurn, ReadOnlySpan<Quaternion>.Empty);
        }

        /// <summary>
        /// The root, turned by <paramref name="turn"/> from the pose <paramref name="root"/> it had, held where its joints
        /// hold it: no further than each joint it has with a child of its own allows (<see cref="Within"/>), the child turned
        /// <paramref name="turns"/>[c] (none given: as it lies). The sway's spin is left as it is: it is what the root would
        /// have, and wakes with. No allocation.
        /// </summary>
        internal Quaternion Held(Quaternion turn, Quaternion root, ReadOnlySpan<Quaternion> turns)
        {
            var back = Quaternion.Inverse(root);
            bool own = turns.IsEmpty;
            // one child's clamp can undo another's: over them again while one still cuts (at most four times)
            for (int pass = 0; pass < 4; pass++)
            {
                bool cut = false;
                for (int c = 1; c < Parts.Length; c++)
                {
                    ref var part = ref Parts[c];
                    if (Plan.Bodies[c].Parent != 0 || part.Joint == null) continue;
                    var child = own ? part.NowTurn : turns[c];
                    var joint = part.Joint!;
                    // the joint's turn from the rest pose, in the child's frame (where the joint's axis is given), within its limits
                    var now = Quaternion.Inverse(child) * turn * root * part.RestTurn;
                    now = Within(now, joint.axis, joint.angularYLimit.limit, joint.highAngularXLimit.limit, out bool here);
                    if (!here) continue;
                    cut = true;
                    turn = child * now * Quaternion.Inverse(part.RestTurn) * back;
                }
                if (!cut) break;
            }
            // the clamps are products of many turns: kept unit, as a body's rotation has to be
            return turn.normalized;
        }

        /// <summary>
        /// <paramref name="turn"/> (a joint's turn from the rest pose, in its body's frame) brought back within its limits: a
        /// twist of at most <paramref name="twist"/> about <paramref name="axis"/>, and a swing of at most
        /// <paramref name="swing"/> off it (the same two angles <see cref="SwingTwist"/> reads); <paramref name="cut"/>
        /// says whether it had to.
        /// </summary>
        private static Quaternion Within(Quaternion turn, Vector3 axis, float swing, float twist, out bool cut)
        {
            cut = false;
            var n = axis.sqrMagnitude > 1e-12f ? axis.normalized : Vector3.up;
            var along = turn * n;
            float off = Vector3.Angle(n, along);
            if (off > swing)
            {
                var way = Vector3.Cross(along, n);
                if (way.sqrMagnitude > 1e-12f) turn = Quaternion.AngleAxis(off - swing, way.normalized) * turn;
                cut = true;
                along = turn * n;
            }
            // the twist: what is left of the turn once its swing is taken out (a turn about the axis)
            var wind = Quaternion.FromToRotation(along, n) * turn;
            if (wind.w < 0) wind = new Quaternion(-wind.x, -wind.y, -wind.z, -wind.w);
            float by = 2 * Mathf.Atan2(wind.x * n.x + wind.y * n.y + wind.z * n.z, wind.w) * Mathf.Rad2Deg;
            if (Mathf.Abs(by) > twist)
            {
                turn = Quaternion.AngleAxis(twist * Mathf.Sign(by) - by, along) * turn;
                cut = true;
            }
            return turn;
        }

        // ---- lane B488: what the capsules cover, level -------------------------------------------------------------------

        /// <summary>
        /// Lane B488: both ends of every capsule's axis, level, where the rig is: a pusher's where its bones have put it for
        /// the next step, a body awake where its bodies are, a body asleep and swaying where it is drawn. No allocation.
        /// </summary>
        private void Footprint()
        {
            var sway = Sway;
            bool drawn = sway.Asleep && !Pusher;
            for (int b = 0; b < Parts.Length; b++)
            {
                ref var part = ref Parts[b];
                Vector3 at;
                Quaternion turn;
                if (Pusher) { at = part.Target; turn = part.TargetTurn; }
                else if (drawn) sway.Place(b == 0, part.Now, part.NowTurn, out at, out turn);
                else { at = part.Body.position; turn = part.Body.rotation; }
                var axis = turn * Vector3.up;
                _ends[2 * b] = new Vector3(at.x + axis.x * part.Half, 0, at.z + axis.z * part.Half);
                _ends[2 * b + 1] = new Vector3(at.x - axis.x * part.Half, 0, at.z - axis.z * part.Half);
            }
        }

        /// <summary>
        /// Lane B488: the way, in units and level, from this rig's capsules to <paramref name="other"/>'s: between the
        /// nearest two of them as they stand (each capsule's footprint on the ground: its axis, widened by its radius), less
        /// their radii: 0 when they touch, below it when they overlap. With <paramref name="under"/> it stops at the first
        /// pair nearer than that and returns their way (so <c>Gap(other, reach) &lt; reach</c> asks whether anything of one is
        /// within <c>reach</c> of the other). No allocation.
        /// </summary>
        internal float Gap(RagdollRig other, float under = float.MaxValue)
        {
            if (Parts.Length == 0 || other.Parts.Length == 0) return under;
            Footprint(); other.Footprint();
            var theirs = other.Parts;
            bool once = under != float.MaxValue;
            float least = under;
            for (int a = 0; a < Parts.Length; a++)
            {
                ref var mine = ref Parts[a];
                float ax = (_ends[2 * a].x + _ends[2 * a + 1].x) * .5f, az = (_ends[2 * a].z + _ends[2 * a + 1].z) * .5f;
                float around = mine.Radius + mine.Half;
                for (int b = 0; b < theirs.Length; b++)
                {
                    // the cheap test first (once some pair has set the pace): each capsule lies within its own half-length and radius of its centre
                    float span = least + mine.Radius + theirs[b].Radius;
                    float wide = around + theirs[b].Radius + theirs[b].Half + span;
                    if (wide < 1e9f)
                    {
                        float dx = ax - (other._ends[2 * b].x + other._ends[2 * b + 1].x) * .5f, dz = az - (other._ends[2 * b].z + other._ends[2 * b + 1].z) * .5f;
                        if (dx * dx + dz * dz > wide * wide) continue;
                    }
                    float way = Mathf.Sqrt(SqWay(_ends[2 * a], _ends[2 * a + 1], other._ends[2 * b], other._ends[2 * b + 1])) - mine.Radius - theirs[b].Radius;
                    if (way < least)
                    {
                        if (once) return way;
                        least = way;
                    }
                }
            }
            return least;
        }

        /// <summary>The squared distance, level, between the nearest points of the segments <c>p1-q1</c> and <c>p2-q2</c> (their y is nothing).</summary>
        private static float SqWay(Vector3 p1, Vector3 q1, Vector3 p2, Vector3 q2)
        {
            float d1x = q1.x - p1.x, d1z = q1.z - p1.z, d2x = q2.x - p2.x, d2z = q2.z - p2.z, rx = p1.x - p2.x, rz = p1.z - p2.z;
            float a = d1x * d1x + d1z * d1z, e = d2x * d2x + d2z * d2z, f = d2x * rx + d2z * rz, s, t;
            if (a < 1e-6f && e < 1e-6f) { s = t = 0f; }
            else if (a < 1e-6f) { s = 0f; t = Mathf.Clamp01(f / e); }
            else
            {
                float c = d1x * rx + d1z * rz;
                if (e < 1e-6f) { t = 0f; s = Mathf.Clamp01(-c / a); }
                else
                {
                    float b = d1x * d2x + d1z * d2z, under = a * e - b * b;
                    s = under > 1e-6f ? Mathf.Clamp01((b * f - c * e) / under) : 0f;
                    t = (b * s + f) / e;
                    if (t < 0f) { t = 0f; s = Mathf.Clamp01(-c / a); }
                    else if (t > 1f) { t = 1f; s = Mathf.Clamp01((b - c) / a); }
                }
            }
            float dx = (p1.x + d1x * s) - (p2.x + d2x * t), dz = (p1.z + d1z * s) - (p2.z + d2z * t);
            return dx * dx + dz * dz;
        }

        /// <summary>The lowest point of any body's capsule.</summary>
        public float Lowest()
        {
            float least = float.MaxValue;
            for (int b = 0; b < Parts.Length; b++) least = Mathf.Min(least, Bottom(b));
            return least;
        }

        /// <summary>The lowest point of body <paramref name="b"/>'s capsule.</summary>
        public float Bottom(int b)
        {
            var capsule = Parts[b].Capsule;
            float half = Mathf.Max(0, capsule.height / 2 - capsule.radius);
            return Parts[b].Body.position.y - Mathf.Abs((Parts[b].Body.rotation * Vector3.up).y) * half - capsule.radius;
        }

        /// <summary>How far the worst joint has been pulled apart, in units.</summary>
        public float Stretch()
        {
            float most = 0;
            for (int b = 0; b < Parts.Length; b++)
            {
                var joint = Parts[b].Joint;
                if (joint == null || joint.connectedBody == null) continue;
                var mine = Parts[b].Body.position + Parts[b].Body.rotation * joint.anchor;
                var other = joint.connectedBody.position + joint.connectedBody.rotation * joint.connectedAnchor;
                most = Mathf.Max(most, Vector3.Distance(mine, other));
            }
            return most;
        }

        /// <summary>
        /// Lane B278: takes the rig out of the physics scene at once, kept for later (<see cref="Reach"/> brings it back).
        /// A pusher whose fighter falls is parked: its kinematic capsules on the same bones never share a step with the
        /// limp rig (switching collisions off left them in the scene), and it is not made again when the fighter stands.
        /// </summary>
        public void Park()
        {
            if (Root == null) return;
            Awake = false;
            Root.SetActive(false);
        }

        /// <summary>
        /// Takes the rig out of the physics scene now and destroys it. Lane B278: <c>Object.Destroy</c> waits for the frame's
        /// end, and the director steps PhysX before that (in <c>LateUpdate</c>), so a rig that left would take part in one
        /// more step beside the rig that replaced it. Deactivating it first removes its bodies, joints and capsules at once.
        /// </summary>
        public void Destroy()
        {
            if (Root == null) return;
            Root.SetActive(false);
            Awake = false;
            if (DeferredDestroyForTests != null) DeferredDestroyForTests(Root);
            else if (Application.isPlaying) UnityEngine.Object.Destroy(Root);
            else UnityEngine.Object.DestroyImmediate(Root);
        }

        /// <summary>Tests: stands in for play mode's <c>Object.Destroy</c>, which leaves the object until the frame's end.</summary>
        internal static Action<GameObject>? DeferredDestroyForTests;
    }
}
