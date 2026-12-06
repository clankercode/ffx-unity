// FFXU (lanes B41, B104, B115): the third-person camera's distance steps, the Free camera's field of view, and
// what the see-through fade needs; pure, for the tests.
#nullable enable
using UnityEngine;

namespace FFXU.Runtime.Cameras
{
    /// <summary>How wide the third-person see-through circle is around the leader (lane B115): Small (4 leader heights),
    /// Normal (6 leader heights, default), Large (9 leader heights), each clamped on screen so Large never covers more
    /// than B104's Small (20% of the view). Enum ordinals (0, 1, 2) match B104's Small / Half / Large.</summary>
    public enum SeeThroughSize { Small, Normal, Large }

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
        /// edge's share of the radius, the margin short of the chest, and the floor guard (height slack and blend band
        /// in leader heights, and the upward-normal ramp).</summary>
        public const float SeeKeep = .25f, SeeEdge = .30f, SeeMarginHeights = .45f;
        public const float SeeFloorHeights = .15f, SeeFloorBandHeights = .25f, SeeFloorUpMin = .45f, SeeFloorUpMax = .65f;

        /// <summary>Operations-menu labels for <see cref="SeeThroughSize"/>.</summary>
        public static readonly string[] SeeSizeNames = { "Small", "Normal", "Large" };

        /// <summary>Parses a <see cref="SeeThroughSize"/> name (case-insensitive); maps B104's "Half the view" / "Half"
        /// to <see cref="SeeThroughSize.Normal"/>, "Small" to Small and "Large" to Large. Blank or unknown values return
        /// <paramref name="fallback"/>.</summary>
        public static SeeThroughSize ParseSeeThroughSize(string? value, SeeThroughSize fallback = SeeThroughSize.Normal)
        {
            if (string.IsNullOrWhiteSpace(value)) return fallback;
            switch (value.Trim().ToLowerInvariant())
            {
                case "small":
                case "0":
                    return SeeThroughSize.Small;
                case "normal":
                case "half":
                case "half the view":
                case "half-the-view":
                case "half_the_view":
                case "1":
                    return SeeThroughSize.Normal;
                case "large":
                case "2":
                    return SeeThroughSize.Large;
                default:
                    return fallback;
            }
        }

        /// <summary>Circle diameter at the leader's distance, in leader heights (lane B115): Small 4×, Normal 6×, Large 9×.</summary>
        public static float SeeDiameterHeights(SeeThroughSize size) => size switch
        {
            SeeThroughSize.Small => 4f,
            SeeThroughSize.Large => 9f,
            _ => 6f,
        };

        /// <summary>Upper limit on the share of the visible screen area covered by the circle when zoomed in: Small 6%,
        /// Normal 11%, Large 20% (B104's Small, so even Large never exceeds it while all three stay distinct).</summary>
        public static float SeeMaxScreenShare(SeeThroughSize size) => size switch
        {
            SeeThroughSize.Small => .06f,
            SeeThroughSize.Large => .20f,
            _ => .11f,
        };

        /// <summary>Minimum circle radius in half-height units (scaled by min(1, aspect) for portrait windows), so a
        /// wall right in front of the leader never stays opaque at extreme zoom-out or wide field of view.</summary>
        public const float SeeMinScreenRadius = .08f;

        private static bool Finite(Vector3 v) => float.IsFinite(v.x) && float.IsFinite(v.y) && float.IsFinite(v.z);

        /// <summary>On-screen circle radius in half-height units (1 = half the viewport height, round in pixels at every
        /// aspect ratio) for a circle of <paramref name="diameterHeights"/> leader heights at depth
        /// <paramref name="chestDepth"/>, clamped between <see cref="SeeMinScreenRadius"/> and the circle covering
        /// <paramref name="maxScreenShare"/> of the viewport (0 when off).</summary>
        public static float SeeCircleRadius(float diameterHeights, float leaderHeight, float chestDepth, float tanY,
            float aspect, float maxScreenShare)
        {
            if (!float.IsFinite(diameterHeights) || !float.IsFinite(leaderHeight) || !float.IsFinite(chestDepth)
                || !float.IsFinite(tanY) || !float.IsFinite(aspect) || !float.IsFinite(maxScreenShare)
                || diameterHeights <= 0 || leaderHeight <= 0 || chestDepth <= 1e-2f || tanY <= 1e-5f || aspect <= 0
                || maxScreenShare <= 0)
                return 0;
            float worldRadius = diameterHeights * .5f * leaderHeight / (chestDepth * tanY);
            float edgeLimit = Mathf.Min(1f, aspect);
            float maxRadius = Mathf.Min(Mathf.Sqrt(4f * maxScreenShare * aspect / Mathf.PI), edgeLimit);
            float minRadius = Mathf.Min(SeeMinScreenRadius * edgeLimit, maxRadius);
            float radius = Mathf.Clamp(worldRadius, minRadius, maxRadius);
            return float.IsFinite(radius) ? radius : 0;
        }

        /// <summary>The six shader vectors fed to <c>SeeThrough.hlsl</c> and evaluated by <see cref="SeeThroughKeep"/>.</summary>
        public readonly struct SeeThroughFrame
        {
            public readonly Vector4 From, Right, Up, Fwd, Depth, Params;

            public SeeThroughFrame(Vector4 from, Vector4 right, Vector4 up, Vector4 fwd, Vector4 depth, Vector4 @params)
            {
                From = from; Right = right; Up = up; Fwd = fwd; Depth = depth; Params = @params;
            }

            public static SeeThroughFrame Off => default;
        }

        /// <summary>Builds the per-camera see-through vectors for a pixel-round on-screen circle centred on
        /// <paramref name="chest"/>, sized to <paramref name="diameterHeights"/> leader heights at the leader's depth
        /// and clamped to <paramref name="maxScreenShare"/> of the viewport, stopping a margin short of the chest and
        /// keeping upward-facing floor near or below <paramref name="feetY"/> whole.</summary>
        public static SeeThroughFrame MakeSeeThrough(Vector3 eye, Vector3 right, Vector3 up, Vector3 forward,
            float verticalFovDegrees, float aspect, Vector3 chest, float feetY, float leaderHeight,
            float diameterHeights, float maxScreenShare, float keep = SeeKeep, float edgeShare = SeeEdge)
        {
            if (!Finite(eye) || !Finite(right) || !Finite(up) || !Finite(forward) || !Finite(chest)
                || !float.IsFinite(feetY) || !float.IsFinite(verticalFovDegrees) || !float.IsFinite(aspect)
                || !float.IsFinite(leaderHeight) || !float.IsFinite(diameterHeights) || !float.IsFinite(maxScreenShare)
                || !float.IsFinite(keep) || !float.IsFinite(edgeShare)
                || diameterHeights <= 0 || maxScreenShare <= 0 || leaderHeight <= 0
                || verticalFovDegrees <= 0 || verticalFovDegrees >= 180f || aspect <= 0)
                return SeeThroughFrame.Off;
            if (forward.sqrMagnitude <= 1e-8f || right.sqrMagnitude <= 1e-8f || up.sqrMagnitude <= 1e-8f)
                return SeeThroughFrame.Off;
            var f = forward.normalized;
            var dChest = chest - eye;
            float zc = Vector3.Dot(dChest, f);
            if (!float.IsFinite(zc) || zc <= 1e-2f) return SeeThroughFrame.Off;
            float margin = leaderHeight * SeeMarginHeights;
            float stop = zc - margin;
            if (!float.IsFinite(stop) || stop <= 1e-3f) return SeeThroughFrame.Off;
            float tanY = Mathf.Tan(verticalFovDegrees * .5f * Mathf.Deg2Rad);
            if (!float.IsFinite(tanY) || tanY <= 1e-5f) return SeeThroughFrame.Off;
            float radius = SeeCircleRadius(diameterHeights, leaderHeight, zc, tanY, aspect, maxScreenShare);
            if (!(radius > 0)) return SeeThroughFrame.Off;
            var rx = right.normalized / tanY;
            var uy = up.normalized / tanY;
            float cx = Vector3.Dot(dChest, rx) / zc;
            float cy = Vector3.Dot(dChest, uy) / zc;
            if (!float.IsFinite(cx) || !float.IsFinite(cy)) return SeeThroughFrame.Off;
            float floorY = feetY + leaderHeight * SeeFloorHeights;
            float floorBand = leaderHeight * SeeFloorBandHeights;
            return new SeeThroughFrame(
                new Vector4(eye.x, eye.y, eye.z, radius),
                new Vector4(rx.x, rx.y, rx.z, cx),
                new Vector4(uy.x, uy.y, uy.z, cy),
                new Vector4(f.x, f.y, f.z, stop),
                new Vector4(margin, floorY, floorBand, 0),
                new Vector4(keep, edgeShare, SeeFloorUpMin, SeeFloorUpMax));
        }

        /// <summary>Convenience overload taking a <see cref="SeeThroughSize"/> preset.</summary>
        public static SeeThroughFrame MakeSeeThrough(Vector3 eye, Vector3 right, Vector3 up, Vector3 forward,
            float verticalFovDegrees, float aspect, Vector3 chest, float feetY, float leaderHeight,
            SeeThroughSize size, float keep = SeeKeep, float edgeShare = SeeEdge) =>
            MakeSeeThrough(eye, right, up, forward, verticalFovDegrees, aspect, chest, feetY, leaderHeight,
                SeeDiameterHeights(size), SeeMaxScreenShare(size), keep, edgeShare);

        /// <summary>How much of a point stays drawn (1 outside the on-screen circle, at or behind the leader less the
        /// margin, or on upward-facing floor near or below the leader's feet; down to <see cref="SeeKeep"/> at the
        /// centre); as the shader computes it.</summary>
        public static float SeeThroughKeep(Vector3 w, Vector3 n, in SeeThroughFrame frame)
        {
            float radius = frame.From.w;
            if (!(radius > 0)) return 1;
            var v = w - new Vector3(frame.From.x, frame.From.y, frame.From.z);
            float z = Vector3.Dot(v, new Vector3(frame.Fwd.x, frame.Fwd.y, frame.Fwd.z));
            float stop = frame.Fwd.w;
            if (!(z > 1e-3f && z < stop)) return 1;
            var screen = new Vector2(
                Vector3.Dot(v, new Vector3(frame.Right.x, frame.Right.y, frame.Right.z)),
                Vector3.Dot(v, new Vector3(frame.Up.x, frame.Up.y, frame.Up.z))) / z;
            float d = (screen - new Vector2(frame.Right.w, frame.Up.w)).magnitude;
            if (d >= radius) return 1;
            float edge = Mathf.Max(radius * frame.Params.y, 1e-3f);
            float margin = Mathf.Max(frame.Depth.x, 1e-2f);
            float inside = (1 - SmoothStep(radius - edge, radius, d)) * Mathf.Clamp01((stop - z) / margin);
            float nLenSq = Vector3.Dot(n, n);
            if (nLenSq > 1e-8f)
            {
                var nn = n / Mathf.Sqrt(nLenSq);
                if (Vector3.Dot(nn, -v) < 0) nn = -nn;
                float floorBand = Mathf.Max(frame.Depth.z, 1e-2f);
                float floorKeep = SmoothStep(frame.Params.z, frame.Params.w, nn.y)
                    * (1 - SmoothStep(frame.Depth.y, frame.Depth.y + floorBand, w.y));
                inside *= 1 - floorKeep;
            }
            return Mathf.Lerp(1, frame.Params.x, inside);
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
