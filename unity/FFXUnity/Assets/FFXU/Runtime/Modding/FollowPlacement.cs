// FFXU (lane B248, thunder-plains): where a window that follows a battler is drawn.
using System;
using FFXU.Runtime.UI;
using UnityEngine;

namespace FFXU.Modding
{
    /// <summary>
    /// A window that follows a battler (<c>ffxu.ui.window</c> with <c>follow</c>) is drawn over that battler's head. The
    /// owner, 2026-12-10 (Thunder Plains, a Gold Element): "the monster's HP is off the top of the screen": a monster at the
    /// top edge pushed its label out of the picture. The label is now kept whole inside its layer: centred on the head, moved
    /// in from the edges, under the head when there is no room above it; when the battler is off the screen the label stays
    /// at the nearest edge with a mark that says which way (<see cref="Marker"/>). One rule for every window that follows a
    /// battler, whichever mod made it.
    /// </summary>
    public readonly struct FollowPlacement
    {
        /// <summary>Keep this many pixels free around the label inside its layer.</summary>
        public const float Margin = 8;
        /// <summary>A head this far (a fraction of the screen) outside the picture still counts as on it: its label
        /// sits at the edge without a mark, so a head that hovers on the edge does not blink one.</summary>
        public const float Edge = 0.1f;
        public const char None = '\0', Up = '^', Down = 'v', LeftMark = '<', RightMark = '>';

        /// <summary>The window is drawn.</summary>
        public readonly bool Shown;
        /// <summary>The window's top left, in its layer's pixels.</summary>
        public readonly float X, Y;
        /// <summary>The window is under the head (there was no room above it).</summary>
        public readonly bool Below;
        /// <summary>Which way the battler is when it is off the screen; <see cref="None"/> when it is on it.</summary>
        public readonly char Marker;

        private FollowPlacement(bool shown, float x, float y, bool below, char marker)
        {
            Shown = shown; X = x; Y = y; Below = below; Marker = marker;
        }

        /// <summary>The hidden placement.</summary>
        public static FollowPlacement Hidden => new FollowPlacement(false, 0, 0, false, None);

        /// <summary>
        /// Where the window goes. <paramref name="inFront"/>: the head is in front of the camera (otherwise nothing is
        /// known about its place); <paramref name="headX"/> and <paramref name="headY"/> the point to draw it over, in the
        /// layer's pixels, with the window's own offset already in it; <paramref name="fx"/> and <paramref name="fy"/> the
        /// head as a fraction of the screen (0..1 on it); <paramref name="w"/> and <paramref name="h"/> the window's size.
        /// </summary>
        public static FollowPlacement Place(bool inFront, float headX, float headY, float fx, float fy, float w, float h,
            float layerW, float layerH) => Place(inFront, headX, headY, fx, fy, w, h, layerW, layerH, default);

        /// <summary>
        /// Lane B252 (the owner, 2026-12-13: "Camera3053ato3600" at the top centre): as <see cref="Place(bool,float,float,float,float,float,float,float,float)"/>,
        /// kept clear of <paramref name="keepOut"/> (in the layer's pixels; empty: nothing), the part of the screen FFXU's
        /// own battle HUD draws there (the battle camera indicator). A window that would cross it is moved under it, so
        /// a label pinned to the top edge never sits on that HUD's text.
        /// </summary>
        public static FollowPlacement Place(bool inFront, float headX, float headY, float fx, float fy, float w, float h,
            float layerW, float layerH, UnityEngine.Rect keepOut)
        {
            var p = PlaceFree(inFront, headX, headY, fx, fy, w, h, layerW, layerH);
            if (!p.Shown || !(keepOut.width > 0f) || !(keepOut.height > 0f)) return p;
            w = Math.Max(w, 0f); h = Math.Max(h, 0f);
            bool crosses = p.X < keepOut.xMax && p.X + w > keepOut.xMin && p.Y < keepOut.yMax && p.Y + h > keepOut.yMin;
            if (!crosses) return p;
            float y = Clamp(keepOut.yMax + Margin * 0.5f, Margin, Math.Max(Margin, layerH - Margin - h));
            return new FollowPlacement(true, p.X, y, p.Below || y > headY - h, p.Marker);
        }

        /// <summary>
        /// Lane B349: places a battler-following mod window using the shared smooth <see cref="HudAvoidance"/> rule
        /// against all live HUD keep-outs (command menu, party HP, CTB bar, camera bar, boss/fiend bars, and earlier
        /// mod windows), temporally eased from <paramref name="prevOffset"/> to prevent jitter. Zero allocations.
        /// </summary>
        public static FollowPlacement Place(bool inFront, float headX, float headY, float fx, float fy, float w, float h,
            float layerW, float layerH, ReadOnlySpan<HudKeepOut> keepOuts, Vector2 prevOffset, bool wasPlaced, float motion,
            out Vector2 newOffset)
        {
            newOffset = default;
            var p = PlaceFree(inFront, headX, headY, fx, fy, w, h, layerW, layerH);
            if (!p.Shown) return p;
            w = Math.Max(w, 0f); h = Math.Max(h, 0f);
            if (keepOuts.Length == 0 || w <= 0f || h <= 0f) return p;
            const float gap = Margin * 0.75f;
            float margin = HudAvoidance.DefaultMargin(gap);
            var viewport = new Rect(Margin, Margin, Math.Max(0f, layerW - 2f * Margin), Math.Max(0f, layerH - 2f * Margin));
            var baseRect = new Rect(p.X, p.Y, w, h);
            Vector2 targetOff = HudAvoidance.Resolve(baseRect, keepOuts, viewport, gap, margin, prevOffset.y, wasPlaced);
            Vector2 curOff = HudAvoidance.StepOffset(prevOffset, targetOff, wasPlaced, motion);
            var finalRect = HudAvoidance.ClampToViewport(new Rect(baseRect.x + curOff.x, baseRect.y + curOff.y, w, h), viewport);
            newOffset = new Vector2(finalRect.x - baseRect.x, finalRect.y - baseRect.y);
            return new FollowPlacement(true, finalRect.x, finalRect.y, p.Below || finalRect.y > headY - h, p.Marker);
        }

        private static FollowPlacement PlaceFree(bool inFront, float headX, float headY, float fx, float fy, float w, float h,
            float layerW, float layerH)
        {
            if (!inFront || !(layerW > 0f) || !(layerH > 0f) || !Finite(headX) || !Finite(headY) || !Finite(fx) || !Finite(fy)) return Hidden;
            w = Math.Max(w, 0f); h = Math.Max(h, 0f);
            float x = Clamp(headX - w * 0.5f, Margin, Math.Max(Margin, layerW - Margin - w));
            bool below = headY - h < Margin;
            float y = below ? headY : headY - h;
            y = Clamp(y, Margin, Math.Max(Margin, layerH - Margin - h));
            return new FollowPlacement(true, x, y, below, MarkFor(fx, fy));
        }

        /// <summary>The mark for a head at fraction (<paramref name="fx"/>, <paramref name="fy"/>) of the screen: the side it
        /// is furthest past; none while it is on the screen or within <see cref="Edge"/> of it.</summary>
        public static char MarkFor(float fx, float fy)
        {
            float pastX = fx < -Edge ? -Edge - fx : fx > 1f + Edge ? fx - (1f + Edge) : 0f;
            float pastY = fy < -Edge ? -Edge - fy : fy > 1f + Edge ? fy - (1f + Edge) : 0f;
            if (pastX <= 0f && pastY <= 0f) return None;
            if (pastX >= pastY) return fx < 0f ? LeftMark : RightMark;
            return fy < 0f ? Up : Down;
        }

        private static bool Finite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);
        private static float Clamp(float v, float lo, float hi) => v < lo ? lo : v > hi ? hi : v;
    }
}
