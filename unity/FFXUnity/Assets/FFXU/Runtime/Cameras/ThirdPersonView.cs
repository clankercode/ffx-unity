// FFXU (lane B41, third-person-view): the third-person camera's distance steps, the Free camera's field of view, and
// what the see-through fade needs; pure, for the tests.
#nullable enable
using UnityEngine;

namespace FFXU.Runtime.Cameras
{
    public static class ThirdPersonView
    {
        /// <summary>The third-person distance's limits (×, of the boom at zoom 1). The owner, 2026-12-05: "let the
        /// third-person distance option go up to like 10x".</summary>
        public const float MinZoom = .45f, MaxZoom = 10;
        /// <summary>Distance steps a doubling (the operations menu's row): 2^(1/5), about 15% a step, so a step is as
        /// big a change near 0.5 as near 10, and the steps meet 1, 2, 4 and 8 exactly.</summary>
        public const int StepsPerDoubling = 5;

        /// <summary>The distance one step on from <paramref name="zoom"/> (<paramref name="direction"/> -1 nearer, +1
        /// farther), on the grid 2^(k/5), clamped to the limits.</summary>
        public static float StepZoom(float zoom, int direction)
        {
            if (float.IsNaN(zoom) || zoom <= 0) zoom = 1;
            float k = Mathf.Round(Mathf.Log(zoom, 2) * StepsPerDoubling) + System.Math.Sign(direction);
            return Mathf.Clamp(Mathf.Pow(2, k / StepsPerDoubling), MinZoom, MaxZoom);
        }

        /// <summary>The wheel's zoom: ×0.88 a notch in, ×1.14 a notch out, within the limits.</summary>
        public static float WheelZoom(float zoom, float wheel) =>
            wheel == 0 ? zoom : Mathf.Clamp(zoom * (wheel > 0 ? .88f : 1.14f), MinZoom, MaxZoom);

        // ---- the see-through fade (SeeThrough.hlsl's SeeThroughKeep, the same arithmetic) ----------------------------

        /// <summary>What scenery in the way keeps of itself (the rest dropped in the screen-door pattern), the soft
        /// edge's share of the radius, the capsule's radius and the margin short of the chest, in leader heights.</summary>
        public const float SeeKeep = .25f, SeeEdge = .45f, SeeRadiusHeights = .6f, SeeMarginHeights = .45f;

        /// <summary>How much of a point stays drawn (1 outside the cone from <paramref name="from"/> to
        /// <paramref name="to"/>, down to <see cref="SeeKeep"/> on its axis); as the shader computes it.</summary>
        public static float SeeThroughKeep(Vector3 w, Vector3 from, Vector3 to, float radius, float margin, float keep = SeeKeep, float edgeShare = SeeEdge)
        {
            if (radius <= 0) return 1;
            var ab = to - from;
            float len = Mathf.Max(ab.magnitude, 1e-2f);
            margin = Mathf.Max(margin, 1e-2f);
            float t = Vector3.Dot(w - from, ab) / (len * len);
            float stop = 1 - margin / len;
            if (t < 0 || t > stop) return 1;
            float d = (from + ab * t - w).magnitude;
            float r = radius * Mathf.Lerp(.25f, 1, Mathf.Clamp01(t / Mathf.Max(stop, 1e-3f)));
            float edge = Mathf.Max(r * edgeShare, 1e-3f);
            float inside = (1 - SmoothStep(r - edge, r, d)) * Mathf.Clamp01((stop - t) * len / margin);
            return Mathf.Lerp(1, keep, inside);
        }

        private static float SmoothStep(float a, float b, float x)
        {
            float t = Mathf.Clamp01((x - a) / (b - a));
            return t * t * (3 - 2 * t);
        }

        /// <summary>The Free camera's field of view limits and its step (degrees).</summary>
        public const float MinFov = 20, MaxFov = 100, FovStep = 5;

        /// <summary>The Free camera's field of view after a wheel turn: a notch in narrows it by 8%, out widens it,
        /// within <see cref="MinFov"/> and <see cref="MaxFov"/>.</summary>
        public static float WheelFov(float fov, float wheel) =>
            wheel == 0 ? fov : Mathf.Clamp(fov * (wheel > 0 ? .92f : 1 / .92f), MinFov, MaxFov);
    }
}
