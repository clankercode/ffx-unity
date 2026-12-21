// FFXU (lane B524, review): the field loop's planner, split from the driver so EditMode can prove it on a
// synthetic walk mesh. Plans a 12-point ring on open floor clear of every exit (25-unit margin, consecutive
// points joined by a walk-mesh path), trying the asked radius down to the smallest allowed at the leader's
// floor first, then at centres offset toward the open floor's middle; when no ring fits it falls back to a
// there-and-back leg. Extracted unchanged from FieldLoopDriver's TryPlanRing/TryRingAt/TryPlanLeg.
#nullable enable
using System;
using System.Collections.Generic;
using FFXU.Runtime.Field.ClickToMove;
using FFXU.Runtime.RoomMap;
using UnityEngine;

namespace FFXU.Modding
{
    /// <summary>Plans the loops the field driver walks (B524): a ring, or a there-and-back leg.</summary>
    public static class FieldLoopPlanner
    {
        public const int RingPoints = 12;
        public const float SnapTolerance = 6f;
        public const float ExitMargin = MapExit.KeepClear;
        public const float SnapRadius = 24f;

        /// <summary>
        /// Plans a loop for a leader at <paramref name="playerPos"/> on <paramref name="nav"/>: a ring
        /// (<paramref name="isLeg"/> false, 12 points) at the first radius that holds, else a leg (2 points:
        /// here and the far end). Returns false with a reason when neither fits.
        /// </summary>
        public static bool TryPlan(WalkMeshNav nav, MapExit[] exits, Vector3 playerPos, double askedRadius,
            out List<Vector3> ring, out bool isLeg, out float radius, out Vector3 centre)
        {
            ring = new List<Vector3>(RingPoints);
            isLeg = false;
            radius = 0f;
            centre = default;
            if (!nav.NearestOpenPoint(playerPos, SnapRadius, out Vector3 open, out _)) return false;

            var tries = new[] { askedRadius, 60.0, 45.0, 30.0, ModHost.MinLoopRadius };
            var scratch = new List<Vector3>();
            var openCentre = open;
            if (nav.HasOpenFloor)
            {
                openCentre = (nav.OpenBounds.min + nav.OpenBounds.max) * 0.5f;
                openCentre.y = open.y;
            }
            foreach (double off in new[] { 0.0, 0.5, 1.0 })
            {
                var c = new Vector3(open.x + (openCentre.x - open.x) * (float)off, open.y,
                    open.z + (openCentre.z - open.z) * (float)off);
                if (!nav.NearestOpenPoint(c, SnapRadius, out Vector3 cand, out _)) continue;
                if (off > 0 && (cand - open).sqrMagnitude < 1f) continue;
                if (TryRingAt(nav, exits, cand, tries, ring, scratch, out radius))
                {
                    centre = cand;
                    return true;
                }
            }
            if (TryPlanLeg(nav, exits, playerPos, open, ring, scratch, out radius))
            {
                isLeg = true;
                centre = open;
                return true;
            }
            return false;
        }

        private static bool TryRingAt(WalkMeshNav nav, MapExit[] exits, Vector3 centre, double[] tries,
            List<Vector3> ring, List<Vector3> scratch, out float radius)
        {
            radius = 0f;
            var local = new List<Vector3>(RingPoints);
            foreach (double r in tries)
            {
                if (r < ModHost.MinLoopRadius - 0.01) continue;
                local.Clear();
                bool ok = true;
                for (int i = 0; i < RingPoints && ok; i++)
                {
                    double a = 2.0 * Math.PI * i / RingPoints;
                    var ideal = new Vector3(centre.x + (float)(r * Math.Cos(a)), centre.y, centre.z + (float)(r * Math.Sin(a)));
                    if (!nav.NearestOpenPoint(ideal, SnapTolerance + 2f, out Vector3 snapped, out _)) { ok = false; break; }
                    float dx = snapped.x - ideal.x, dz = snapped.z - ideal.z;
                    if (dx * dx + dz * dz > SnapTolerance * SnapTolerance) { ok = false; break; }
                    if (NearExit(exits, snapped)) { ok = false; break; }
                    local.Add(snapped);
                }
                for (int i = 0; ok && i < RingPoints; i++)
                {
                    if (!nav.FindPath(local[i], local[(i + 1) % RingPoints], scratch)) { ok = false; break; }
                    for (int k = 0; k < scratch.Count; k++)
                        if (NearExit(exits, scratch[k])) { ok = false; break; }
                    if (!ok) break;
                }
                if (!ok) continue;
                ring.Clear();
                ring.AddRange(local);
                radius = (float)r;
                return true;
            }
            return false;
        }

        private static bool TryPlanLeg(WalkMeshNav nav, MapExit[] exits, Vector3 playerPos, Vector3 centre,
            List<Vector3> ring, List<Vector3> scratch, out float radius)
        {
            radius = 0f;
            for (int ringI = 0; ringI < 6; ringI++)
            {
                float dist = 40f + ringI * 40f;
                for (int k = 0; k < 16; k++)
                {
                    double a = 2.0 * Math.PI * k / 16;
                    var ideal = new Vector3(centre.x + dist * (float)Math.Cos(a), centre.y, centre.z + dist * (float)Math.Sin(a));
                    if (!nav.NearestOpenPoint(ideal, SnapRadius, out Vector3 pt, out _)) continue;
                    if (NearExit(exits, pt)) continue;
                    if (!nav.FindPath(playerPos, pt, scratch)) continue;
                    bool clear = true;
                    for (int i = 0; i < scratch.Count; i++)
                        if (NearExit(exits, scratch[i])) { clear = false; break; }
                    if (!clear || scratch.Count < 1) continue;
                    ring.Clear();
                    ring.Add(centre);
                    ring.Add(pt);
                    radius = dist;
                    return true;
                }
            }
            return false;
        }

        public static bool NearExit(MapExit[] exits, Vector3 p)
        {
            for (int i = 0; i < exits.Length; i++)
                if (SegmentDistanceXZ(p, exits[i].A, exits[i].B) < ExitMargin) return true;
            return false;
        }

        private static float SegmentDistanceXZ(Vector3 p, Vector3 a, Vector3 b)
        {
            float abx = b.x - a.x, abz = b.z - a.z;
            float apx = p.x - a.x, apz = p.z - a.z;
            float lenSq = abx * abx + abz * abz;
            float t = lenSq > 1e-6f ? Math.Clamp((apx * abx + apz * abz) / lenSq, 0f, 1f) : 0f;
            float dx = apx - abx * t, dz = apz - abz * t;
            return (float)Math.Sqrt(dx * dx + dz * dz);
        }
    }
}
