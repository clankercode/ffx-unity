// FFXU (lane B349, hud-overlaps): one shared, smooth, zero-allocation keep-out avoidance rule for every HUD piece
// that can meet (fiend/boss bars, command menu, help box, party HP, CTB bar, battle camera bar, minimap, FPS HUD,
// booster badges, capture helper, encounter counter, and mod windows).
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI
{
    /// <summary>Escape direction a keep-out rectangle pushes nearby HUD pieces along.</summary>
    public enum HudAvoidDir : byte
    {
        /// <summary>Push upward (-Y): bottom-anchored HUD (command menu, tabs, help box, party HP).</summary>
        Up = 0,
        /// <summary>Push downward (+Y): top-anchored HUD (battle camera bar, minimap, FPS HUD, booster badges).</summary>
        Down = 1,
        /// <summary>Push leftward (-X): right-edge HUD (CTB turn order bar).</summary>
        Left = 2,
        /// <summary>Push rightward (+X): left-edge HUD (capture helper panel, encounter counter, enemy OD).</summary>
        Right = 3,
        /// <summary>Push vertically (up or down depending on approach side and free room): floating plates and boss band.</summary>
        Vertical = 4,
    }

    /// <summary>One keep-out rectangle in a shared layer's local coordinates.</summary>
    public readonly struct HudKeepOut
    {
        public readonly Rect Bounds;
        public readonly HudAvoidDir Dir;
        /// <summary>
        /// 1 when the obstacle sits against a screen edge (so pieces never slip behind its far edge);
        /// 0 for mid-screen floating obstacles (boss band, other fiend plates).
        /// </summary>
        public readonly byte ScreenEdge;

        public HudKeepOut(Rect bounds, HudAvoidDir dir, bool screenEdge = true)
        {
            Bounds = bounds;
            Dir = dir;
            ScreenEdge = screenEdge ? (byte)1 : (byte)0;
        }

        public bool IsValid => Bounds.width > 0.5f && Bounds.height > 0.5f;
    }

    /// <summary>
    /// Pure, deterministic, zero-allocation smooth HUD keep-out avoidance:
    /// <list type="bullet">
    /// <item>Push is strictly 0 beyond <c>margin</c> on either axis.</item>
    /// <item>Push ramps C¹-smoothly and monotonically from 0 at distance <c>margin</c> to <c>gap</c> at contact,
    /// with derivative in <c>[0, 1]</c>, so pieces glide smoothly to a soft stop with zero snapping and zero
    /// overlap upon contact.</item>
    /// <item>Target offsets are always computed from the piece's un-offset base rectangle and temporally eased over
    /// <c>dt</c>, eliminating feedback-loop oscillation.</item>
    /// </list>
    /// </summary>
    public static class HudAvoidance
    {
        /// <summary>Default smooth ramp width as a multiple of <c>gap</c> (3x gives a C² cubic ramp with zero Pow cost).</summary>
        public const float MarginMultiple = 3f;
        /// <summary>Default minimum smooth ramp width in local pixels when <c>gap</c> is small.</summary>
        public const float MinMargin = 16f;
        /// <summary>Exponential temporal easing rate (s^-1): ~95% settled in ~190 ms with zero overshoot.</summary>
        public const float DefaultEaseSpeed = 16f;

        public static float DefaultMargin(float gap) => gap > 0f ? Mathf.Max(gap * MarginMultiple, MinMargin) : MinMargin;

        public static float EaseAlpha(double dtSec, float speed = DefaultEaseSpeed) =>
            1f - Mathf.Exp(-speed * (float)Math.Max(0.0, dtSec));

        /// <summary>
        /// C¹-smooth, monotone push magnitude for penetration <paramref name="p"/> into a keep-out's influence band
        /// of width <paramref name="margin"/> (<c>p &lt;= 0</c>: distance &gt;= margin; <c>p == margin</c>: touching;
        /// <c>p &gt; margin</c>: overlapping by <c>p - margin</c>).
        /// Guarantees 0 for <c>p &lt;= 0</c>, <c>0 &lt;= f'(p) &lt;= 1</c> everywhere, and <c>gap + (p - margin)</c>
        /// for <c>p &gt;= margin</c> so touching/overlapping pieces clear the keep-out by <paramref name="gap"/>.
        /// </summary>
        public static float SmoothPush(float p, float gap, float margin)
        {
            if (p <= 0f) return 0f;
            if (gap <= 0f) return p > margin ? p - margin : 0f;
            float m = margin > gap ? margin : gap * 2f;
            if (p >= m) return gap + (p - m);
            float u = p / m;
            float k = m / gap;
            if (Mathf.Abs(k - 3f) < 1e-4f) return gap * u * u * u;
            if (Mathf.Abs(k - 4f) < 1e-4f) { float u2 = u * u; return gap * u2 * u2; }
            if (Mathf.Abs(k - 2f) < 1e-4f) return gap * u * u;
            return gap * Mathf.Pow(u, k);
        }

        /// <summary>
        /// C¹-smooth orthogonal proximity weight in [0, 1]: 0 when <paramref name="sep"/> &gt;= <paramref name="margin"/>,
        /// 1 when <paramref name="sep"/> &lt;= 0 (overlapping on the orthogonal axis), smoothstep in between.
        /// </summary>
        public static float SmoothProximity(float sep, float margin)
        {
            if (sep <= 0f) return 1f;
            if (margin <= 0f || sep >= margin) return 0f;
            float u = 1f - sep / margin;
            return u * u * (3f - 2f * u);
        }

        /// <summary>Temporally eases a piece's avoidance offset toward <paramref name="targetOffset"/> without feedback.</summary>
        public static Vector2 StepOffset(Vector2 prevOffset, Vector2 targetOffset, bool wasPlaced, float motion)
        {
            if (!float.IsFinite(targetOffset.x) || !float.IsFinite(targetOffset.y)) return Vector2.zero;
            if (!wasPlaced || !float.IsFinite(prevOffset.x) || !float.IsFinite(prevOffset.y) || motion >= 0.999f)
                return targetOffset;
            if (motion <= 0f) return prevOffset;
            return new Vector2(
                Mathf.Lerp(prevOffset.x, targetOffset.x, motion),
                Mathf.Lerp(prevOffset.y, targetOffset.y, motion));
        }

        /// <summary>True when two rectangles strictly overlap in area.</summary>
        public static bool Intersects(Rect a, Rect b) =>
            a.xMin < b.xMax && a.xMax > b.xMin && a.yMin < b.yMax && a.yMax > b.yMin;

        /// <summary>
        /// Computes the target displacement <c>(dx, dy)</c> that smoothly clears <paramref name="baseRect"/> from all
        /// <paramref name="keepOuts"/> inside <paramref name="viewport"/>. Always stateless in <paramref name="baseRect"/>
        /// (never feeds back previous eased positions) except for a small side-selection hysteresis on mid-screen
        /// <see cref="HudAvoidDir.Vertical"/> obstacles. Zero heap allocations.
        /// </summary>
        public static Vector2 Resolve(
            Rect baseRect,
            ReadOnlySpan<HudKeepOut> keepOuts,
            Rect viewport,
            float gap,
            float margin,
            float prevOffsetY = 0f,
            bool wasPlaced = false)
        {
            int count = keepOuts.Length;
            if (count <= 0)
            {
                Rect c = ClampToViewport(baseRect, viewport);
                return new Vector2(c.x - baseRect.x, c.y - baseRect.y);
            }

            float m = margin > gap ? margin : DefaultMargin(gap);
            Rect r = baseRect;

            // Stack-allocated index scratch for deterministic topological ordering (zero heap alloc).
            const int MaxStack = 64;
            int n = Math.Min(count, MaxStack);
            Span<int> idx = stackalloc int[n];

            // 1-4. Edge keep-outs (Up, Down, Left, Right). Run up to 2 passes so a horizontal push (Left/Right) that
            // moves r into a vertical keep-out's X span (or vice versa) still clears both keep-outs cleanly.
            for (int pass = 0; pass < 2; pass++)
            {
                float x0 = r.x, y0 = r.y;

                // 1. Bottom-anchored Up keep-outs (sorted bottom-to-top: largest yMin first so stacked bottom panels cascade once)
                int kCount = 0;
                for (int i = 0; i < n; i++)
                    if (keepOuts[i].IsValid && keepOuts[i].Dir == HudAvoidDir.Up)
                        idx[kCount++] = i;
                SortDescYMin(idx, kCount, keepOuts);
                for (int i = 0; i < kCount; i++)
                    ApplyUp(ref r, keepOuts[idx[i]], gap, m);

                // 2. Top-anchored Down keep-outs (sorted top-to-bottom: smallest yMax first so stacked top panels cascade once)
                kCount = 0;
                for (int i = 0; i < n; i++)
                    if (keepOuts[i].IsValid && keepOuts[i].Dir == HudAvoidDir.Down)
                        idx[kCount++] = i;
                SortAscYMax(idx, kCount, keepOuts);
                for (int i = 0; i < kCount; i++)
                    ApplyDown(ref r, keepOuts[idx[i]], gap, m);

                float xBeforeHoriz = r.x;

                // 3. Right-edge Left keep-outs (CTB bar), sorted right-to-left (largest xMin first)
                kCount = 0;
                for (int i = 0; i < n; i++)
                    if (keepOuts[i].IsValid && keepOuts[i].Dir == HudAvoidDir.Left)
                        idx[kCount++] = i;
                SortDescXMin(idx, kCount, keepOuts);
                for (int i = 0; i < kCount; i++)
                    ApplyLeft(ref r, keepOuts[idx[i]], gap, m);

                // 4. Left-edge Right keep-outs (left-side capture/counter panels), sorted left-to-right (smallest xMax first)
                kCount = 0;
                for (int i = 0; i < n; i++)
                    if (keepOuts[i].IsValid && keepOuts[i].Dir == HudAvoidDir.Right)
                        idx[kCount++] = i;
                SortAscXMax(idx, kCount, keepOuts);
                for (int i = 0; i < kCount; i++)
                    ApplyRight(ref r, keepOuts[idx[i]], gap, m);

                // Only need a second edge pass when Left/Right moved r horizontally (could enter an Up/Down X span).
                if (Mathf.Abs(r.x - xBeforeHoriz) <= 0.01f) break;
                if (pass == 0 && Mathf.Abs(r.x - x0) <= 0.01f && Mathf.Abs(r.y - y0) <= 0.01f) break;
            }

            // 5. Mid-screen Vertical keep-outs (boss band, already-placed fiend plates), evaluated at the horizontal
            // position after Left/Right edge avoidance. Bottom-to-top cascades upward pushes; if any obstacle pushes
            // downward (e.g. top-of-screen or below boss band), follow with a top-to-bottom downward cascade so r
            // cannot land on a lower Vertical obstacle that was already processed.
            int vCount = 0;
            for (int i = 0; i < n; i++)
                if (keepOuts[i].IsValid && keepOuts[i].Dir == HudAvoidDir.Vertical)
                    idx[vCount++] = i;
            if (vCount > 0)
            {
                float yBeforeVert = r.y;
                SortDescYMin(idx, vCount, keepOuts);
                bool pushedDown = false;
                for (int i = 0; i < vCount; i++)
                {
                    ApplyVertical(ref r, keepOuts[idx[i]], keepOuts, n, viewport, gap, m, prevOffsetY, wasPlaced, out bool down);
                    if (down) pushedDown = true;
                }
                if (pushedDown && vCount > 1)
                {
                    SortAscYMax(idx, vCount, keepOuts);
                    for (int i = 0; i < vCount; i++)
                    {
                        ref readonly var k = ref keepOuts[idx[i]];
                        // Only cascade downward past lower Vertical obstacles that r actually entered or sits below
                        // (never pull r downward through an obstacle it already sits cleanly above).
                        if (r.yMax > k.Bounds.yMin)
                            ApplyDown(ref r, k, gap, m);
                    }
                }

                // If Vertical moved r vertically into a Left/Right edge keep-out's Y span, re-clear Left/Right once.
                if (Mathf.Abs(r.y - yBeforeVert) > 0.01f)
                {
                    int kCount = 0;
                    for (int i = 0; i < n; i++)
                        if (keepOuts[i].IsValid && keepOuts[i].Dir == HudAvoidDir.Left)
                            idx[kCount++] = i;
                    SortDescXMin(idx, kCount, keepOuts);
                    for (int i = 0; i < kCount; i++)
                        ApplyLeft(ref r, keepOuts[idx[i]], gap, m);

                    kCount = 0;
                    for (int i = 0; i < n; i++)
                        if (keepOuts[i].IsValid && keepOuts[i].Dir == HudAvoidDir.Right)
                            idx[kCount++] = i;
                    SortAscXMax(idx, kCount, keepOuts);
                    for (int i = 0; i < kCount; i++)
                        ApplyRight(ref r, keepOuts[idx[i]], gap, m);
                }
            }

            // 6. Keep whole inside viewport
            r = ClampToViewport(r, viewport);
            return new Vector2(r.x - baseRect.x, r.y - baseRect.y);
        }

        private static void ApplyUp(ref Rect r, in HudKeepOut k, float gap, float margin)
        {
            float sepX = Mathf.Max(r.xMin - k.Bounds.xMax, k.Bounds.xMin - r.xMax);
            float wx = SmoothProximity(sepX, margin);
            if (wx <= 0f) return;
            if (k.ScreenEdge == 0 && r.yMin >= k.Bounds.yMax) return;
            float p = r.yMax - (k.Bounds.yMin - margin);
            if (p <= 0f) return;
            float push = wx * SmoothPush(p, gap, margin);
            r.y -= push;
        }

        private static void ApplyDown(ref Rect r, in HudKeepOut k, float gap, float margin)
        {
            float sepX = Mathf.Max(r.xMin - k.Bounds.xMax, k.Bounds.xMin - r.xMax);
            float wx = SmoothProximity(sepX, margin);
            if (wx <= 0f) return;
            if (k.ScreenEdge == 0 && r.yMax <= k.Bounds.yMin) return;
            float p = (k.Bounds.yMax + margin) - r.yMin;
            if (p <= 0f) return;
            float push = wx * SmoothPush(p, gap, margin);
            r.y += push;
        }

        private static void ApplyLeft(ref Rect r, in HudKeepOut k, float gap, float margin)
        {
            float sepY = Mathf.Max(r.yMin - k.Bounds.yMax, k.Bounds.yMin - r.yMax);
            float wy = SmoothProximity(sepY, margin);
            if (wy <= 0f) return;
            if (k.ScreenEdge == 0 && r.xMin >= k.Bounds.xMax) return;
            float p = r.xMax - (k.Bounds.xMin - margin);
            if (p <= 0f) return;
            float push = wy * SmoothPush(p, gap, margin);
            r.x -= push;
        }

        private static void ApplyRight(ref Rect r, in HudKeepOut k, float gap, float margin)
        {
            float sepY = Mathf.Max(r.yMin - k.Bounds.yMax, k.Bounds.yMin - r.yMax);
            float wy = SmoothProximity(sepY, margin);
            if (wy <= 0f) return;
            if (k.ScreenEdge == 0 && r.xMax <= k.Bounds.xMin) return;
            float p = (k.Bounds.xMax + margin) - r.xMin;
            if (p <= 0f) return;
            float push = wy * SmoothPush(p, gap, margin);
            r.x += push;
        }

        private static void ApplyVertical(ref Rect r, in HudKeepOut k, ReadOnlySpan<HudKeepOut> all, int count,
            Rect viewport, float gap, float margin, float prevOffsetY, bool wasPlaced, out bool pushedDown)
        {
            pushedDown = false;
            float sepX = Mathf.Max(r.xMin - k.Bounds.xMax, k.Bounds.xMin - r.xMax);
            float wx = SmoothProximity(sepX, margin);
            if (wx <= 0f) return;

            // Completely outside the vertical influence band on both sides -> zero push
            float sepAbove = k.Bounds.yMin - r.yMax; // >0 when r is above k
            float sepBelow = r.yMin - k.Bounds.yMax; // >0 when r is below k
            if (sepAbove >= margin || sepBelow >= margin) return;

            float aboveY = k.Bounds.yMin - gap - r.height;
            float belowY = k.Bounds.yMax + gap;
            var testUp = new Rect(r.x, aboveY, r.width, r.height);
            var testDown = new Rect(r.x, belowY, r.width, r.height);
            bool canUp = aboveY >= viewport.yMin
                && !HitsAnyEdgeDir(testUp, all, count, HudAvoidDir.Down)
                && !HitsAnyEdgeDir(testUp, all, count, HudAvoidDir.Left)
                && !HitsAnyEdgeDir(testUp, all, count, HudAvoidDir.Right);
            bool canDown = belowY + r.height <= viewport.yMax
                && !HitsAnyEdgeDir(testDown, all, count, HudAvoidDir.Up)
                && !HitsAnyEdgeDir(testDown, all, count, HudAvoidDir.Left)
                && !HitsAnyEdgeDir(testDown, all, count, HudAvoidDir.Right);

            bool pushUp;
            if (sepAbove > 0f)
            {
                // Approaching cleanly from above with no overlap: keep pushing gently upward (never teleport across k)
                pushUp = true;
            }
            else if (sepBelow > 0f)
            {
                // Approaching cleanly from below with no overlap: keep pushing gently downward (never teleport across k)
                pushUp = false;
            }
            else
            {
                // Overlapping vertically: prefer whichever side fits cleanly, with small hysteresis near center
                if (canUp && !canDown) pushUp = true;
                else if (canDown && !canUp) pushUp = false;
                else
                {
                    float hyst = wasPlaced ? (prevOffsetY > 0.5f ? -r.height * 0.25f : prevOffsetY < -0.5f ? r.height * 0.25f : 0f) : 0f;
                    pushUp = r.center.y <= k.Bounds.center.y + hyst;
                }
            }

            if (pushUp)
            {
                float p = r.yMax - (k.Bounds.yMin - margin);
                if (p > 0f) r.y -= wx * SmoothPush(p, gap, margin);
            }
            else
            {
                float p = (k.Bounds.yMax + margin) - r.yMin;
                if (p > 0f)
                {
                    r.y += wx * SmoothPush(p, gap, margin);
                    pushedDown = true;
                }
            }
        }

        private static bool HitsAnyEdgeDir(Rect test, ReadOnlySpan<HudKeepOut> all, int count, HudAvoidDir dir)
        {
            for (int i = 0; i < count; i++)
                if (all[i].IsValid && all[i].Dir == dir && Intersects(test, all[i].Bounds))
                    return true;
            return false;
        }

        public static Rect ClampToViewport(Rect r, Rect viewport)
        {
            float maxX = Mathf.Max(viewport.xMin, viewport.xMax - r.width);
            float maxY = Mathf.Max(viewport.yMin, viewport.yMax - r.height);
            return new Rect(Mathf.Clamp(r.x, viewport.xMin, maxX), Mathf.Clamp(r.y, viewport.yMin, maxY), r.width, r.height);
        }

        private static void SortDescYMin(Span<int> idx, int count, ReadOnlySpan<HudKeepOut> k)
        {
            for (int i = 1; i < count; i++)
            {
                int cur = idx[i];
                float v = k[cur].Bounds.yMin;
                int j = i;
                while (j > 0 && k[idx[j - 1]].Bounds.yMin < v) { idx[j] = idx[j - 1]; j--; }
                idx[j] = cur;
            }
        }

        private static void SortAscYMax(Span<int> idx, int count, ReadOnlySpan<HudKeepOut> k)
        {
            for (int i = 1; i < count; i++)
            {
                int cur = idx[i];
                float v = k[cur].Bounds.yMax;
                int j = i;
                while (j > 0 && k[idx[j - 1]].Bounds.yMax > v) { idx[j] = idx[j - 1]; j--; }
                idx[j] = cur;
            }
        }

        private static void SortDescXMin(Span<int> idx, int count, ReadOnlySpan<HudKeepOut> k)
        {
            for (int i = 1; i < count; i++)
            {
                int cur = idx[i];
                float v = k[cur].Bounds.xMin;
                int j = i;
                while (j > 0 && k[idx[j - 1]].Bounds.xMin < v) { idx[j] = idx[j - 1]; j--; }
                idx[j] = cur;
            }
        }

        private static void SortAscXMax(Span<int> idx, int count, ReadOnlySpan<HudKeepOut> k)
        {
            for (int i = 1; i < count; i++)
            {
                int cur = idx[i];
                float v = k[cur].Bounds.xMax;
                int j = i;
                while (j > 0 && k[idx[j - 1]].Bounds.xMax > v) { idx[j] = idx[j - 1]; j--; }
                idx[j] = cur;
            }
        }

        /// <summary>
        /// Converts a live <see cref="VisualElement"/>'s screen bounds into <paramref name="dstLayer"/>'s local space
        /// (works both within the same UIDocument panel and across separate panels such as <see cref="FpsHud"/>).
        /// Returns false when the element is hidden, transparent, unlaid, or detached. Zero heap allocations.
        /// </summary>
        public static bool TryElementRect(VisualElement src, VisualElement dstLayer, out Rect local)
        {
            local = default;
            if (src == null || dstLayer == null || src.panel == null || dstLayer.panel == null) return false;
            if (src.style.visibility == Visibility.Hidden || src.resolvedStyle.visibility == Visibility.Hidden) return false;
            for (var e = src; e != null; e = e.parent)
            {
                var st = e.style;
                if (st.display == DisplayStyle.None) return false;
                if (st.opacity.keyword == StyleKeyword.Undefined && st.opacity.value <= 0.01f) return false;
                var rs = e.resolvedStyle;
                if (rs.display == DisplayStyle.None || rs.opacity <= 0.01f) return false;
            }
            var wb = src.worldBound;
            if (wb.width <= 1f || wb.height <= 1f) return false;
            if (ReferenceEquals(src.panel, dstLayer.panel))
            {
                local = dstLayer.WorldToLocal(wb);
                return local.width > 1f && local.height > 1f;
            }
            var srcRoot = src.panel.visualTree?.worldBound ?? default;
            var dstRoot = dstLayer.panel.visualTree?.worldBound ?? default;
            if (srcRoot.width <= 1f || srcRoot.height <= 1f || dstRoot.width <= 1f || dstRoot.height <= 1f) return false;
            float sx = dstRoot.width / srcRoot.width;
            float sy = dstRoot.height / srcRoot.height;
            var mapped = new Rect(
                dstRoot.x + (wb.x - srcRoot.x) * sx,
                dstRoot.y + (wb.y - srcRoot.y) * sy,
                wb.width * sx,
                wb.height * sy);
            local = dstLayer.WorldToLocal(mapped);
            return local.width > 1f && local.height > 1f;
        }

        /// <summary>
        /// Collects all standing FFXU HUD keep-out rectangles (battle HUD or field minimap, plus top-left FPS HUD and
        /// booster badges) in <paramref name="layer"/>'s local coordinates without allocating.
        /// </summary>
        public static void CollectChromeKeepOuts(VisualElement layer, bool battle, bool includeMinimap, List<HudKeepOut> into)
        {
            if (layer == null || into == null) return;

            if (battle)
            {
                BattleHudView.CollectKeepOuts(layer, into);
            }
            else if (includeMinimap && RoomMap.MapView.MinimapShown)
            {
                var corner = RoomMap.MapView.Corner;
                if (TryElementRect(corner, layer, out Rect mini))
                {
                    var caption = RoomMap.MapView.Caption;
                    if (TryElementRect(caption, layer, out Rect cap))
                    {
                        float x0 = Mathf.Min(mini.xMin, cap.xMin);
                        float y0 = Mathf.Min(mini.yMin, cap.yMin);
                        float x1 = Mathf.Max(mini.xMax, cap.xMax);
                        float y1 = Mathf.Max(mini.yMax, cap.yMax);
                        mini = Rect.MinMaxRect(x0, y0, x1, y1);
                    }
                    into.Add(new HudKeepOut(mini, HudAvoidDir.Down, screenEdge: true));
                }
            }

            // Top-left FPS HUD and booster badges (both field and battle)
            if (TryElementRect(FpsHud.CardElement, layer, out Rect fpsRect))
                into.Add(new HudKeepOut(fpsRect, HudAvoidDir.Down, screenEdge: true));
            var boosters = Ui.Instance?.Boosters;
            if (boosters != null)
            {
                if (TryElementRect(boosters.BadgeElement, layer, out Rect badgeRect))
                    into.Add(new HudKeepOut(badgeRect, HudAvoidDir.Down, screenEdge: true));
                if (TryElementRect(boosters.TipElement, layer, out Rect tipRect))
                    into.Add(new HudKeepOut(tipRect, HudAvoidDir.Down, screenEdge: true));
            }

            // Lane B384: while a blitzball match runs, keep anchored mod windows clear of the radar, the game's
            // bottom-right TIME/score box, the bottom-left circular minimap, the top-left play menu, the top-right
            // stat rows, and the technique card.
            if (!battle && Ui.Instance?.Blitz is { Shown: true } blitz)
            {
                Rect radarRect = TryElementRect(blitz.Box, layer, out Rect rBox)
                    ? rBox
                    : Blitz.BlitzRadar.ComputeLayout(layer.layout.size);
                Rect? techRect = Ui.Instance?.BlitzCards is { TechsShown: true } cards
                    && TryElementRect(cards.TechBox, layer, out Rect tBox)
                    ? tBox
                    : (Rect?)null;
                CollectBlitzMatchKeepOuts(layer.layout.size, radarRect, techRect, into);
            }
        }

        /// <summary>
        /// Lane B384: appends keep-out rectangles for every blitzball match HUD element (the game's bottom-right
        /// TIME/score box, bottom-left minimap, top-left play menu, top-right stat rows, FFXU's radar, and the
        /// technique card) in panel-local coordinates. Pure math overload for EditMode layout verification.
        /// </summary>
        public static void CollectBlitzMatchKeepOuts(Vector2 panelSize, Rect radarRect, Rect? techRect, List<HudKeepOut> into)
        {
            if (into == null || !(panelSize.x > 1f) || !(panelSize.y > 1f)) return;
            var frame = MessageView.DesignFrame(panelSize);

            // 1. Game's bottom-right TIME / Score box (starts at ~67% of the 16:9 frame width and ~77.5% of height,
            //    extending to the panel's right edge with screenEdge: true so ultra-wide 21:9 windows also clear
            //    the entire TIME/score strip instead of straddling the left team crest).
            float timeLeft = frame.x + frame.width * 0.67f;
            var timeScore = new Rect(
                timeLeft,
                frame.y + frame.height * 0.775f,
                Mathf.Max(0f, panelSize.x - timeLeft),
                frame.height * 0.225f);
            into.Add(new HudKeepOut(timeScore, HudAvoidDir.Left, screenEdge: true));

            // 2. FFXU's whole-pool radar (right side, between top-right stat rows and bottom-right TIME/score)
            if (radarRect.width > 1f && radarRect.height > 1f)
                into.Add(new HudKeepOut(radarRect, HudAvoidDir.Down, screenEdge: false));

            // 3. Game's top-right stat rows (up to 5 rows ending at ~33.6% of the 16:9 frame)
            var statRows = new Rect(
                frame.x + frame.width * 0.65f,
                frame.y,
                frame.width * 0.35f,
                frame.height * 0.336f);
            into.Add(new HudKeepOut(statRows, HudAvoidDir.Down, screenEdge: true));

            // 4. Game's top-left play menu (Breakthrough / Action Commands / Pass to:)
            var playMenu = new Rect(
                frame.x,
                frame.y,
                frame.width * 0.35f,
                frame.height * 0.35f);
            into.Add(new HudKeepOut(playMenu, HudAvoidDir.Down, screenEdge: true));

            // 5. Game's bottom-left circular minimap
            var blitzMinimap = new Rect(
                frame.x,
                frame.y + frame.height * 0.64f,
                frame.width * 0.25f,
                frame.height * 0.36f);
            into.Add(new HudKeepOut(blitzMinimap, HudAvoidDir.Right, screenEdge: true));

            // 6. FFXU's technique card (left side while Action Commands / technique pick is open)
            if (techRect.HasValue && techRect.Value.width > 1f && techRect.Value.height > 1f)
                into.Add(new HudKeepOut(techRect.Value, HudAvoidDir.Right, screenEdge: false));
        }
    }
}
