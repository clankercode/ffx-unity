// FFXU (lane R6, foliage): views for the foliage check that look at the plants, chosen by rule in any room.
#nullable enable
using System.Collections.Generic;
using FFXU.Runtime.Cameras;
using UnityEngine;

namespace FFXU.Runtime.Looks.Foliage
{
    /// <summary>A camera pose for a picture.</summary>
    internal struct FoliageView
    {
        public string Name;
        public Vector3 Eye, Target;
        public float Fov;
    }

    /// <summary>
    /// Picks views of the room's foliage for the check's pictures. The game's own camera often looks past the plants
    /// (the owner, 2026-12-05: "the 3rd screenshot is on the map with underwater plants, just isn't looking at them"),
    /// so the check also frames the densest cluster of plants above the water, the densest under it (from under the
    /// surface), and the densest patch of generated grass. The room's triangles (the third-person camera's colliders,
    /// <see cref="RoomColliders"/>) keep each eye clear of walls and out of the ground.
    /// </summary>
    internal static class FoliageViews
    {
        /// <summary>The middle and size of the densest cluster of points (a grid of <paramref name="cell"/> units).</summary>
        internal static bool Densest(IReadOnlyList<Vector3> points, float cell, out Vector3 middle, out float radius)
        {
            middle = default; radius = 0;
            if (points.Count == 0) return false;
            var counts = new Dictionary<(int, int), int>();
            foreach (var p in points)
            {
                var key = (Mathf.FloorToInt(p.x / cell), Mathf.FloorToInt(p.z / cell));
                counts[key] = counts.TryGetValue(key, out int n) ? n + 1 : 1;
            }
            (int, int) best = default;
            int bestCount = -1;
            foreach (var kv in counts)
            {
                int sum = 0;
                for (int dx = -1; dx <= 1; dx++)
                    for (int dz = -1; dz <= 1; dz++)
                        if (counts.TryGetValue((kv.Key.Item1 + dx, kv.Key.Item2 + dz), out int n)) sum += n;
                if (sum > bestCount) { bestCount = sum; best = kv.Key; }
            }
            var centre = new Vector2((best.Item1 + .5f) * cell, (best.Item2 + .5f) * cell);
            var near = new List<Vector3>();
            foreach (var p in points)
                if ((new Vector2(p.x, p.z) - centre).sqrMagnitude <= cell * cell * 2.25f) near.Add(p);
            if (near.Count == 0) return false;
            var sumP = Vector3.zero;
            foreach (var p in near) sumP += p;
            middle = sumP / near.Count;
            var distances = new List<float>();
            foreach (var p in near) distances.Add((p - middle).magnitude);
            distances.Sort();
            radius = distances[(int)(distances.Count * .8f)];
            return true;
        }

        /// <summary>
        /// An eye looking at <paramref name="target"/> from <paramref name="distance"/>: round the target by turns and
        /// at two heights, the first whose line to the target is clear of the room for most of the way, that stands over
        /// a floor and above the walk mesh's (not inside the ground), and that keeps to the water's side asked for.
        /// </summary>
        internal static bool Aim(RoomColliders room, Vector3 target, float distance, float pitch, float? below,
            RoomMap.WalkGeometry? floor, out Vector3 eye)
        {
            eye = default;
            float bestClear = -1;
            float[] pitches = { pitch, pitch + 15, Mathf.Max(5, pitch - 12) };
            foreach (float p in pitches)
                for (int turn = 0; turn < 16; turn++)
                {
                    float yaw = turn * 22.5f;
                    var dir = Quaternion.Euler(-p, yaw, 0) * Vector3.forward;
                    for (float d = distance; d >= distance * .45f; d *= .8f)
                    {
                        var at = target - dir * d;
                        if (below is { } level && at.y > level - 3) continue;
                        if (!OverFloor(at)) continue;
                        // above ground: where a person could stand and look, over the walk mesh's floor, not under
                        // it (the room's underside faces up too, so a floor below is not enough)
                        if (below == null && floor != null)
                        {
                            var f = floor.SampleField(at.x, at.z);
                            if (f.x > 60 || at.y < f.y + 2) continue;
                        }
                        // clear from the eye to near the target (the plants themselves stand at the target)
                        float clear = Clear(room, at, target, d);
                        if (clear > bestClear) { bestClear = clear; eye = at; }
                        if (clear >= .999f) break;
                    }
                    if (bestClear >= .999f) return true;
                }
            return bestClear >= .6f;
        }

        private static float Clear(RoomColliders room, Vector3 from, Vector3 to, float length)
        {
            // the share of the way from the eye that the room leaves open, up to 85% (the last stretch is the plants)
            var stop = Vector3.Lerp(from, to, .85f);
            if (!room.Blocks(from, stop)) return 1;
            for (float f = .7f; f > .05f; f -= .15f)
                if (!room.Blocks(from, Vector3.Lerp(from, to, f))) return f;
            return 0;
        }

        /// <summary>Whether a ray straight down from the point meets the front of a floor (the point is not under it).</summary>
        private static bool OverFloor(Vector3 at)
        {
            bool backfaces = Physics.queriesHitBackfaces;
            Physics.queriesHitBackfaces = false;
            bool hit = Physics.Raycast(at, Vector3.down, out var h, 2000, RoomColliders.Mask, QueryTriggerInteraction.Ignore);
            Physics.queriesHitBackfaces = backfaces;
            return hit && h.normal.y > .2f;
        }
    }

    /// <summary>Holds the drawing camera on a view, after the game and the camera modes have placed it.</summary>
    [DefaultExecutionOrder(950)]
    internal sealed class FoliageViewCamera : MonoBehaviour
    {
        public FoliageView? Hold;

        private void LateUpdate()
        {
            if (Hold is not { } v || StateView3D.ClassicCamera is not { } camera) return;
            camera.transform.SetPositionAndRotation(v.Eye, Quaternion.LookRotation(v.Target - v.Eye, Vector3.up));
            camera.ResetProjectionMatrix();
            camera.fieldOfView = v.Fov;
        }
    }
}
