// FFXU (lane B600, mp-figures): where the name tags of the figures go on the screen. Players stand together (at a save
// sphere, at a door, behind the leader), so their tags would lie on one another: the nearest figure's tag keeps its
// place over the head, the others move up over it, or down where the screen ends, past four tags at most: a tag further
// from its head says little, so the rest fade. Where tags cross (lane mp-figures-polish) the order they were stacked in is
// kept until the figures are clearly the other way round, and a tag on its way to its place never lies on another, nor on
// the leader's head: it is held beside the one it meets, then goes over it, and its way back over its own head is eased.
// Pure rectangles, no allocation.
#nullable enable
using System.Collections.Generic;
using UnityEngine;

namespace FFXU.Runtime.Field
{
    /// <summary>One tag's place, kept from frame to frame.</summary>
    internal sealed class RemoteFigureTag
    {
        /// <summary>Free pixels to the screen's edge, and between two tags.</summary>
        public const float Pad = 4f, Gap = 2f;
        /// <summary>A figure must be this much nearer (world units) to take another's place: two side by side do not trade.</summary>
        public const float DepthSlack = 1f;
        /// <summary>The same for two tags stacked by now: figures that cross in depth do not turn their tags over at once.</summary>
        public const float SwapSlack = 6f;
        /// <summary>A tag is held beside one it meets at most this far (pixels) from its head, then it goes over or under it.</summary>
        public const float MaxAside = 48f;
        /// <summary>A tag that has to move by more than this share of its height in one frame fades in at its new place.</summary>
        private const float Hop = 0.75f;
        /// <summary>So many other tags a tag moves past; one that needs more has no place.</summary>
        public const int Levels = 4;

        /// <summary>Over the figure's head, kept on the screen by <see cref="Arrange"/>.</summary>
        public Rect Wanted;
        /// <summary>Where it goes clear of the others.</summary>
        public Rect Box;
        /// <summary>From the camera to the figure.</summary>
        public float Depth;
        /// <summary>The way up (negative) or down from <see cref="Wanted"/>, eased.</summary>
        public float Shift { get; private set; }
        /// <summary>The way right or left (negative) from <see cref="Wanted"/>, eased back to none.</summary>
        public float Aside { get; private set; }
        /// <summary>Where it is drawn in this frame.</summary>
        public Rect Drawn => new Rect(Wanted.x + Aside, Wanted.y + Shift, Wanted.width, Wanted.height);
        /// <summary>There was a free place for it.</summary>
        public bool Placed { get; private set; }
        /// <summary>How much of it is seen, eased: toward 1 with a place, toward 0 without one.</summary>
        public float Alpha { get; private set; }
        /// <summary>Without a place and faded out: nothing of it is drawn.</summary>
        public bool Gone => !Placed && Alpha < 0.02f;

        /// <summary>It has a place in the order by depth (<see cref="Arrange"/>).</summary>
        private bool _ranked;
        /// <summary>It was drawn in the last frame, and where.</summary>
        private bool _was;
        private Rect _last;
        /// <summary><see cref="Shift"/> in the last frame.</summary>
        private float _lastShift;
        /// <summary>This frame's <see cref="Drawn"/> is clear of the tags settled before it.</summary>
        private bool _settled;

        /// <summary>It is no longer among the tags: when it comes back it is a new one.</summary>
        public void Leave() => _ranked = _was = false;

        /// <summary>Moves toward the place found; a tag not seen before is there at once. One without a place fades where it is.</summary>
        public void Step(float dt, bool appears)
        {
            Alpha = RemoteFigures.Ease(Alpha, Placed ? 1f : 0f, dt);
            _lastShift = Shift;
            if (!Placed) return;
            float to = Box.y - Wanted.y;
            Shift = appears ? to : RemoteFigures.Ease(Shift, to, dt);
            Aside = appears ? 0f : RemoteFigures.Ease(Aside, 0f, dt);
            if (appears) _was = false;
        }

        /// <summary>
        /// After every tag's <see cref="Step"/>: takes each tag that would be drawn on one before it, or on something taken, off
        /// that. Two that were side by side stay so while that is near the head; else the tag goes over the other, or under it,
        /// as they are arranged. The list is <see cref="Arrange"/>'s, as it left it.
        /// </summary>
        public static void Settle(List<RemoteFigureTag> tags, List<Rect> taken, float w, float h)
        {
            for (int i = 0; i < tags.Count; i++)
            {
                var t = tags[i];
                t._settled = false;
                if (!t.Placed) continue;
                var at = t.Drawn;
                bool moved = false, clear = false;
                for (int step = 0; step <= 2 * (i + taken.Count); step++)
                {
                    var other = Under(tags, i, at);
                    var o = other != null ? other.Drawn : default;
                    if (other == null && !Under(taken, at, out o)) { clear = true; break; }
                    if (!moved && t.Beside(other != null ? t.SideOf(other) : t.SideOf(o), at, o, taken, w, out float x)) { at.x = x; continue; }
                    if (!moved) { moved = true; at.x = t.Wanted.x + t.Aside; }
                    at.y = (other != null ? t.Over(other) : t.Over(o)) ? o.yMin - Gap - at.height : o.yMax + Gap;
                }
                // squeezed between others: its arranged place, unseen until there is a way to it
                if (!clear || at.y < 0f || at.yMax > h) { clear = false; at = t.Box; }
                t.Aside = at.x - t.Wanted.x;
                t.Shift = at.y - t.Wanted.y;
                if (!clear || (moved && t._was && Mathf.Abs(t.Shift - t._lastShift) > Hop * at.height)) t.Alpha = 0f;
                t._settled = clear;
            }
            // only now: each was compared with where the others were in the last frame
            for (int i = 0; i < tags.Count; i++)
            {
                var t = tags[i];
                t._was = t.Placed;
                t._last = t.Drawn;
            }
        }

        /// <summary>The first tag settled before <paramref name="count"/> that <paramref name="at"/> would lie on.</summary>
        private static RemoteFigureTag? Under(List<RemoteFigureTag> tags, int count, in Rect at)
        {
            for (int i = 0; i < count; i++)
                if (tags[i]._settled && Near(at, tags[i].Drawn, 0f)) return tags[i];
            return null;
        }

        /// <summary>The first taken rectangle that <paramref name="at"/> would lie on.</summary>
        private static bool Under(List<Rect> taken, in Rect at, out Rect on)
        {
            for (int i = 0; i < taken.Count; i++)
                if (Near(at, taken[i], 0f)) { on = taken[i]; return true; }
            on = default;
            return false;
        }

        /// <summary>Whether it passes over another tag, not under it: as they are arranged where one is stacked on the other, else
        /// (it is on its way back to its head) on the side it was on, so it does not drop through the other.</summary>
        private bool Over(RemoteFigureTag other) => _was && other._was && !Stacked(this, other)
            ? _last.yMin <= other._last.yMin : Box.y <= other.Box.y;

        /// <summary>The same for something taken: it has no last frame, so where it is now stands for that.</summary>
        private bool Over(in Rect o) =>
            (_was && !Stacked(Wanted, o) ? _last.center.y : Box.center.y) <= o.center.y;

        /// <summary>The side of another tag it was on in the last frame: 1 right, -1 left, 0 when they were not side by side.</summary>
        private int SideOf(RemoteFigureTag other)
        {
            if (!_was || !other._was) return 0;
            if (_last.xMin >= other._last.xMax - 0.01f) return 1;
            return _last.xMax <= other._last.xMin + 0.01f ? -1 : 0;
        }

        /// <summary>The same for something taken. It may have moved onto the tag since: they were side by side when the way out
        /// is shorter sideways than up or down.</summary>
        private int SideOf(in Rect o)
        {
            if (!_was) return 0;
            float right = _last.xMin - o.xMax, left = o.xMin - _last.xMax;
            if (Mathf.Max(right, left) < Mathf.Max(_last.yMin - o.yMax, o.yMin - _last.yMax)) return 0;
            return right >= left ? 1 : -1;
        }

        /// <summary>The place beside <paramref name="o"/> on a side of it (<c>SideOf</c>); false without a side, and where that is
        /// too far from the head, off the screen or on something taken.</summary>
        private bool Beside(int side, Rect at, in Rect o, List<Rect> taken, float w, out float x)
        {
            x = side > 0 ? o.xMax : o.xMin - at.width;
            if (side == 0 || Mathf.Abs(x - Wanted.x) > MaxAside || x < 0f || x + at.width > w) return false;
            at.x = x;
            return !Under(taken, at, out _);
        }

        /// <summary>
        /// Finds every tag's place on a screen of w x h: clear of each other and of <paramref name="taken"/>. The list is
        /// left in the order of depth and must be the same one each frame, so equal depths keep their order.
        /// </summary>
        public static void Arrange(List<RemoteFigureTag> tags, List<Rect> taken, float w, float h)
        {
            for (int i = 1; i < tags.Count; i++)
            {
                var t = tags[i];
                int at = i;
                while (at > 0 && tags[at - 1].Depth > t.Depth + Slack(tags[at - 1], t)) { tags[at] = tags[at - 1]; at--; }
                tags[at] = t;
            }
            for (int i = 0; i < tags.Count; i++) tags[i]._ranked = true;
            for (int i = 0; i < tags.Count; i++)
            {
                var t = tags[i];
                t.Wanted = Clamp(t.Wanted, w, h);
                t.Box = t.Wanted;
                // down only where the top of the screen ends the way up
                t.Placed = Slide(tags, i, taken, t, true, h, out bool ended) || (ended && Slide(tags, i, taken, t, false, h, out _));
                if (!t.Placed) t.Box = t.Wanted;
            }
        }

        /// <summary>How much nearer one of two must be to take the other's place: more while their tags are stacked.</summary>
        private static float Slack(RemoteFigureTag a, RemoteFigureTag b) =>
            a._ranked && b._ranked && Stacked(a, b) ? SwapSlack : DepthSlack;

        /// <summary>Whether one has to be over the other: over their heads they would share some of the screen's width.</summary>
        private static bool Stacked(RemoteFigureTag a, RemoteFigureTag b) => Stacked(a.Wanted, b.Wanted);

        private static bool Stacked(in Rect a, in Rect b) => a.xMin < b.xMax + Gap && b.xMin < a.xMax + Gap;

        public static Rect Clamp(Rect r, float w, float h)
        {
            r.x = Mathf.Max(Pad, Mathf.Min(r.x, w - Pad - r.width));
            r.y = Mathf.Max(Pad, Mathf.Min(r.y, h - Pad - r.height));
            return r;
        }

        /// <summary>From its wanted place up (or down) past everything in the way; false past <see cref="Levels"/> tags and
        /// at the screen's end (<paramref name="ended"/>).</summary>
        private static bool Slide(List<RemoteFigureTag> tags, int count, List<Rect> taken, RemoteFigureTag t, bool up, float h, out bool ended)
        {
            ended = false;
            var box = t.Wanted;
            int levels = 0;
            // each step passes one obstacle for good, so there are no more steps than obstacles
            for (int step = 0; step <= count + taken.Count; step++)
            {
                if (!InTheWay(tags, count, taken, box, out var other, out bool tag)) { t.Box = box; return true; }
                if (tag && ++levels > Levels) return false;
                box.y = up ? other.yMin - Gap - box.height : other.yMax + Gap;
                if (up ? box.y < Pad : box.yMax > h - Pad) { ended = true; return false; }
            }
            return false;
        }

        private static bool InTheWay(List<RemoteFigureTag> tags, int count, List<Rect> taken, in Rect box, out Rect other, out bool tag)
        {
            tag = true;
            for (int i = 0; i < count; i++)
                if (tags[i].Placed && Near(box, tags[i].Box, Gap)) { other = tags[i].Box; return true; }
            tag = false;
            for (int i = 0; i < taken.Count; i++)
                if (Near(box, taken[i], Gap)) { other = taken[i]; return true; }
            other = default;
            return false;
        }

        /// <summary>Whether two are less than <paramref name="gap"/> apart.</summary>
        private static bool Near(in Rect a, in Rect b, float gap)
        {
            gap -= 0.01f; // a tag put exactly a gap away is clear
            return a.xMin < b.xMax + gap && a.xMax > b.xMin - gap && a.yMin < b.yMax + gap && a.yMax > b.yMin - gap;
        }
    }
}
