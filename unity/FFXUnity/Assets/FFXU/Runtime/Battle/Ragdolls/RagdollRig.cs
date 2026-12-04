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
        }

        public readonly Part[] Parts;
        public readonly RagdollPlan Plan;
        public readonly bool Pusher;
        public readonly GameObject Root;
        /// <summary>The model's size in the world when the rig was made.</summary>
        public readonly float Size;
        public int Shoves;
        public bool Awake { get; private set; }

        /// <summary>
        /// The bodies of <paramref name="plan"/> for a skeleton of <paramref name="bones"/> (parents first) whose bind
        /// pose in the model's space is <paramref name="bind"/>, the model placed by <paramref name="model"/>. They are
        /// made with the bones in the bind pose (a joint's limits are about the pose it is made in; the bones get their
        /// own pose back) and left kinematic: <see cref="Pose"/> lets a limp rig go from where the bones are.
        /// Allocates (once per fall).
        /// </summary>
        public RagdollRig(RagdollPlan plan, IReadOnlyList<Transform> bones, Matrix4x4[] bind, Matrix4x4 model, Transform parent, bool pusher, float mass,
            PhysicsMaterial? material = null)
        {
            Plan = plan; Pusher = pusher;
            Root = new GameObject(pusher ? "R5 pusher" : "R5 ragdoll");
            Root.transform.SetParent(parent, false);
            Parts = new Part[plan.Bodies.Length];
            // the bones in the bind pose for the build, then back
            var saved = new (Vector3, Quaternion)[bones.Count];
            for (int i = 0; i < bones.Count; i++) bones[i].GetLocalPositionAndRotation(out saved[i].Item1, out saved[i].Item2);
            for (int i = 0; i < bones.Count; i++)
            {
                var m = model * bind[i];
                var forward = m.GetColumn(2); var up = m.GetColumn(1);
                if (forward.sqrMagnitude > 1e-12f && up.sqrMagnitude > 1e-12f)
                    bones[i].SetPositionAndRotation(m.GetColumn(3), Quaternion.LookRotation(forward, up));
            }
            float worldSize = 0;
            for (int b = 0; b < Parts.Length; b++)
            {
                var body = plan.Bodies[b];
                ref var part = ref Parts[b];
                part.Lead = bones[body.Lead]; part.Fit = bones[body.Fit];
                part.Centre = body.Centre;
                part.Turn = Quaternion.FromToRotation(Vector3.up, body.Axis);
                float scale = part.Fit.TransformVector(body.Axis).magnitude;
                if (scale < 1e-6f || float.IsNaN(scale)) scale = 1;
                worldSize = Mathf.Max(worldSize, plan.Size * scale / Mathf.Max(1e-6f, body.Axis.magnitude));
                Place(part, out var position, out var rotation);
                var go = new GameObject("body " + b);
                go.transform.SetParent(Root.transform, false);
                go.transform.SetPositionAndRotation(position, rotation);
                var capsule = go.AddComponent<CapsuleCollider>();
                part.Capsule = capsule;
                capsule.direction = 1;
                capsule.radius = body.Radius * scale;
                capsule.height = Mathf.Max(body.Height * scale, 2 * capsule.radius);
                if (material != null) capsule.sharedMaterial = material;
                var rb = go.AddComponent<Rigidbody>();
                rb.isKinematic = true;
                rb.useGravity = !pusher;
                rb.detectCollisions = false;
                rb.mass = Mathf.Max(.04f, body.Share) * mass;
                rb.interpolation = RigidbodyInterpolation.None;
                part.Body = rb; part.At = go.transform;
                if (!pusher) go.AddComponent<RagdollContact>().Rig = this;
            }
            Size = worldSize;
            if (!pusher) Joints(plan, bones);
            for (int i = 0; i < bones.Count; i++) bones[i].SetLocalPositionAndRotation(saved[i].Item1, saved[i].Item2);
        }

        private void Joints(RagdollPlan plan, IReadOnlyList<Transform> bones)
        {
            for (int b = 0; b < Parts.Length; b++)
            {
                var rb = Parts[b].Body;
                rb.linearDamping = .15f; rb.angularDamping = 1.6f;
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
                var pivot = bones[body.Lead].position;
                joint.anchor = at.InverseTransformPoint(pivot);
                // the twist axis runs along the limb: from where it hangs to its middle
                var along = at.InverseTransformPoint(at.position) - joint.anchor;
                joint.axis = along.sqrMagnitude > 1e-6f * Size * Size ? along.normalized : Vector3.up;
                joint.secondaryAxis = Mathf.Abs(Vector3.Dot(joint.axis, Vector3.right)) < .9f ? Vector3.right : Vector3.forward;
                joint.autoConfigureConnectedAnchor = true;
                joint.connectedBody = Parts[body.Parent].Body;
                joint.xMotion = joint.yMotion = joint.zMotion = ConfigurableJointMotion.Locked;
                joint.angularXMotion = joint.angularYMotion = joint.angularZMotion = ConfigurableJointMotion.Limited;
                joint.lowAngularXLimit = new SoftJointLimit { limit = -body.Twist };
                joint.highAngularXLimit = new SoftJointLimit { limit = body.Twist };
                joint.angularYLimit = joint.angularZLimit = new SoftJointLimit { limit = body.Swing };
                joint.enableCollision = false;
                joint.enablePreprocessing = false;
                // a joint pulled apart is put back at once: no stretched limbs
                joint.projectionMode = JointProjectionMode.PositionAndRotation;
                joint.projectionDistance = .01f * Size;
                joint.projectionAngle = 8;
            }
        }

        /// <summary>Where a body is when its capsule's bone is where it is now.</summary>
        private static void Place(in Part part, out Vector3 position, out Quaternion rotation)
        {
            position = part.Fit.TransformPoint(part.Centre);
            rotation = part.Fit.rotation * part.Turn;
        }

        /// <summary>The bodies' places for the pose the bones are in now, into <paramref name="position"/> and <paramref name="rotation"/>.</summary>
        public void Sample(Vector3[] position, Quaternion[] rotation)
        {
            for (int b = 0; b < Parts.Length; b++) Place(Parts[b], out position[b], out rotation[b]);
        }

        /// <summary>
        /// Lets a limp rig go from the pose the bones are in now. <paramref name="before"/> and
        /// <paramref name="beforeTurn"/> are the bodies' places <paramref name="seconds"/> of game time earlier
        /// (<see cref="Sample"/>): what the body was doing carries on, no faster than <paramref name="fastest"/>.
        /// </summary>
        public void Pose(Vector3[] before, Quaternion[] beforeTurn, float seconds, float fastest)
        {
            for (int b = 0; b < Parts.Length; b++)
            {
                ref var part = ref Parts[b];
                Place(part, out var position, out var rotation);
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
                rb.linearVelocity = velocity; rb.angularVelocity = spin;
                rb.WakeUp();
            }
            Awake = true;
        }

        /// <summary>A pusher's bodies are moved to where the bones are now, <paramref name="share"/> of the way from where they were moved to last.</summary>
        public void Follow(bool first, float share)
        {
            for (int b = 0; b < Parts.Length; b++)
            {
                ref var part = ref Parts[b];
                if (first) { part.Was = part.Target; part.WasTurn = part.TargetTurn; Place(part, out part.Now, out part.NowTurn); }
                part.Target = Vector3.Lerp(part.Was, part.Now, share);
                part.TargetTurn = Quaternion.Slerp(part.WasTurn, part.NowTurn, share);
                part.Body.MovePosition(part.Target); part.Body.MoveRotation(part.TargetTurn);
            }
        }

        /// <summary>A pusher that is out of reach takes no part; one that comes into reach starts where its bones are.</summary>
        public void Reach(bool on)
        {
            if (on == Awake) return;
            Awake = on;
            for (int b = 0; b < Parts.Length; b++)
            {
                ref var part = ref Parts[b];
                if (on)
                {
                    Place(part, out part.Now, out part.NowTurn);
                    part.Was = part.Target = part.Now; part.WasTurn = part.TargetTurn = part.NowTurn;
                    part.Body.position = part.Now; part.Body.rotation = part.NowTurn;
                }
                part.Body.detectCollisions = on;
            }
        }

        /// <summary>After the steps of one game update: where the bodies were is kept, and where they are now is read.</summary>
        public void Stepped()
        {
            for (int b = 0; b < Parts.Length; b++)
            {
                ref var part = ref Parts[b];
                part.Was = part.Now; part.WasTurn = part.NowTurn;
                part.Now = part.Body.position; part.NowTurn = part.Body.rotation;
            }
        }

        /// <summary>Puts the model's bones where the bodies are, <paramref name="alpha"/> of the way from the update before to the newest.</summary>
        public void Write(float alpha)
        {
            for (int b = 0; b < Parts.Length; b++)
            {
                ref var part = ref Parts[b];
                var rotation = Quaternion.Slerp(part.WasTurn, part.NowTurn, alpha);
                var position = Vector3.Lerp(part.Was, part.Now, alpha);
                part.Lead.SetPositionAndRotation(position + rotation * part.LeadAt, rotation * part.LeadTurn);
            }
        }

        /// <summary>The first body's place as drawn (the hips, or what the model has for them).</summary>
        public Vector3 Hips(float alpha) => Vector3.Lerp(Parts[0].Was, Parts[0].Now, alpha);

        /// <summary>The fastest any body moves, in units a second.</summary>
        public float Fastest()
        {
            float most = 0;
            for (int b = 0; b < Parts.Length; b++) most = Mathf.Max(most, Parts[b].Body.linearVelocity.magnitude);
            return most;
        }

        /// <summary>The lowest point of any body's capsule.</summary>
        public float Lowest()
        {
            float least = float.MaxValue;
            for (int b = 0; b < Parts.Length; b++)
            {
                var capsule = Parts[b].Capsule;
                float half = Mathf.Max(0, capsule.height / 2 - capsule.radius);
                float y = Parts[b].Body.position.y - Mathf.Abs((Parts[b].Body.rotation * Vector3.up).y) * half - capsule.radius;
                least = Mathf.Min(least, y);
            }
            return least;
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

        public void Destroy()
        {
            if (Root == null) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(Root); else UnityEngine.Object.DestroyImmediate(Root);
        }
    }
}
