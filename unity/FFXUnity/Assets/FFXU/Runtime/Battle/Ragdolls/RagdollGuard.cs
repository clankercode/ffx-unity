#nullable enable
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace FFXU.Runtime.Battle.Ragdolls
{
    /// <summary>
    /// Lane B278: what may be handed to PhysX. A body at a non-finite or absurd place, a turn that is not a rotation, a
    /// speed out of all reason or a capsule of no size (or of a size bigger than any battle) crashes the native step
    /// (<c>physx::Sc::Scene::collideStep</c>: the player closes with no "game stopped" screen). Every value the ragdolls
    /// give the physics passes here first; a body that fails is left out (no ragdoll for it: the game's own fall plays)
    /// and is logged once. Pure (the tests feed it the bad shapes); allocates only to name a failure.
    /// </summary>
    internal static class RagdollGuard
    {
        /// <summary>The farthest any body may be from the origin on any axis, in game units (an arena is a few hundred across).</summary>
        public const float MostCoordinate = 100000f;
        /// <summary>The biggest capsule radius or height, in game units (the biggest monster rig is a few hundred).</summary>
        public const float MostSize = 5000f;
        /// <summary>The smallest capsule radius: PhysX refuses a capsule of no size.</summary>
        public const float LeastRadius = 1e-3f;
        /// <summary>The fastest a body may be set going, units a second, and the fastest spin, radians a second.</summary>
        public const float MostSpeed = 100000f, MostSpin = 1000f;

        /// <summary>The guard itself: on unless <c>--ragdoll-guard=off</c> (only to reproduce a crash with <c>--ragdoll-verify</c>).</summary>
        public static bool On = GameSettings.Arg("ragdoll-guard") is not ("off" or "Off" or "false");
        /// <summary><c>--ragdoll-verify</c>: every body, collider and joint is checked before each physics step and the first bad value is logged.</summary>
        public static bool Verify = GameSettings.Flag("ragdoll-verify");

        public static bool Finite(float f) => !float.IsNaN(f) && !float.IsInfinity(f);
        public static bool Finite(Vector3 v) => Finite(v.x) && Finite(v.y) && Finite(v.z);

        /// <summary>A place PhysX can take: finite, and within <see cref="MostCoordinate"/> on every axis.</summary>
        public static bool Place(Vector3 p) =>
            Finite(p) && Mathf.Abs(p.x) <= MostCoordinate && Mathf.Abs(p.y) <= MostCoordinate && Mathf.Abs(p.z) <= MostCoordinate;

        /// <summary>A turn PhysX can take: finite and near unit length (Unity normalises it; a zero one has no direction).</summary>
        public static bool Turn(Quaternion q)
        {
            if (!Finite(q.x) || !Finite(q.y) || !Finite(q.z) || !Finite(q.w)) return false;
            float n = q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w;
            return n > .25f && n < 4f;
        }

        /// <summary>A speed (or a spin) no larger than <paramref name="most"/>, and finite.</summary>
        public static bool Speed(Vector3 v, float most) => Finite(v) && v.sqrMagnitude <= most * most;

        /// <summary>A capsule PhysX can take: null, or what is wrong with it.</summary>
        public static string? Capsule(float radius, float height)
        {
            if (!Finite(radius) || !Finite(height)) return $"a capsule of radius {radius} and height {height} (not finite)";
            if (radius < LeastRadius) return $"a capsule of radius {radius} (no size)";
            if (radius > MostSize || height > MostSize) return $"a capsule of radius {radius} and height {height} (bigger than any battle)";
            return null;
        }

        /// <summary>A velocity to set: itself when it can be set, else none (a body falls from rest rather than not at all).</summary>
        public static Vector3 SafeSpeed(Vector3 v, float most) => Speed(v, most) ? v : Vector3.zero;

        // ---- the verify scan (--ragdoll-verify): reads everything, logs the first bad value with its owner ----------

        private static int _reported;
        /// <summary>At most this many bad values are logged a session (the first is the one that matters).</summary>
        public const int MostReports = 24;
        public static int Reports => _reported;
        internal static void ResetReports() => _reported = 0;

        /// <summary>Logs one bad value (the first <see cref="MostReports"/> of a session).</summary>
        public static void Report(string what)
        {
            if (_reported >= MostReports) return;
            _reported++;
            Debug.LogWarning("ffx ragdolls: verify: " + what);
        }

        /// <summary>
        /// The verify scan of one rig: each body (alive, active, its place, turn, speed and spin), its capsule and its
        /// joint (a connected body alive and active, finite anchors). Null when all is well, else the first bad value with
        /// its owner (<paramref name="owner"/>, the body's number and the bone it moves). Allocates only for a bad value.
        /// </summary>
        public static string? Scan(RagdollRig rig, string owner) => ScanRig(rig) is { } bad ? owner + bad : null;

        /// <summary><see cref="Scan(RagdollRig, string)"/> with the owner's name made only for a bad value (each step).</summary>
        public static string? Scan(RagdollRig rig, string model, int slot, string role) =>
            ScanRig(rig) is { } bad ? $"{model}#{slot} ({role}){bad}" : null;

        private static string? ScanRig(RagdollRig rig)
        {
            if (rig.Root == null) return ": its rig is destroyed but still stepped";
            for (int b = 0; b < rig.Parts.Length; b++)
            {
                var part = rig.Parts[b];
                if (ScanPart(in part) is { } bad) return $" body {b} (bone {(part.Lead != null ? part.Lead.name : "destroyed")}): {bad}";
            }
            return null;
        }

        /// <summary>One body of <see cref="Scan"/>: null when all is well (no allocation), else what is wrong.</summary>
        private static string? ScanPart(in RagdollRig.Part part)
        {
            if (part.Body == null) return "its rigid body is destroyed";
            if (!part.Body.gameObject.activeInHierarchy) return null;
            var at = part.Body.position;
            if (!Place(at)) return $"at {at}";
            if (!Turn(part.Body.rotation)) return $"turned {part.Body.rotation}";
            if (!part.Body.isKinematic)
            {
                if (!Speed(part.Body.linearVelocity, MostSpeed)) return $"moving {part.Body.linearVelocity}";
                if (!Speed(part.Body.angularVelocity, MostSpin)) return $"spinning {part.Body.angularVelocity}";
            }
            if (part.Capsule == null) return "its capsule is destroyed";
            if (Capsule(part.Capsule.radius, part.Capsule.height) is { } capsule) return capsule;
            if (!Finite(part.Capsule.center)) return $"its capsule's centre {part.Capsule.center}";
            if (part.Joint is { } joint)
            {
                if (joint == null) return "its joint is destroyed";
                if (joint.connectedBody == null) return "its joint is linked to a destroyed body";
                if (!joint.connectedBody.gameObject.activeInHierarchy) return "its joint is linked to a disabled body";
                if (!Finite(joint.anchor) || !Finite(joint.connectedAnchor) || !Finite(joint.axis))
                    return $"its joint's anchor {joint.anchor}, connected {joint.connectedAnchor}, axis {joint.axis}";
            }
            return null;
        }

        /// <summary>The verify scan of the floor: the box and the raised mesh (finite, a mesh while enabled).</summary>
        public static string? ScanFloor(BoxCollider? box, MeshCollider? terrain)
        {
            if (box != null && box.enabled && box.gameObject.activeInHierarchy)
            {
                if (!Place(box.transform.position) || !Finite(box.size) || !Finite(box.center)) return $"the floor box at {box.transform.position} size {box.size}";
            }
            if (terrain != null && terrain.enabled)
            {
                if (terrain.sharedMesh == null) return "the raised floor is enabled without a mesh";
                var bounds = terrain.sharedMesh.bounds;
                if (!Place(bounds.min) || !Place(bounds.max)) return $"the raised floor's bounds {bounds}";
            }
            return null;
        }

        /// <summary>The raised floor's points: all at places PhysX can take (a bad one leaves the raised floor out).</summary>
        public static bool FloorPoints(List<Vector3> points)
        {
            for (int i = 0; i < points.Count; i++) if (!Place(points[i])) return false;
            return true;
        }

        /// <summary>For the logs: a short list of reasons, separated.</summary>
        internal static void Append(StringBuilder sb, string what) => sb.Append(sb.Length == 0 ? "" : "; ").Append(what);
    }
}
