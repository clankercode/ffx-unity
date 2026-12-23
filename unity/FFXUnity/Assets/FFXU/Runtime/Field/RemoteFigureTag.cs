// FFXU (lane B600, mp-figures): where the name tags of the figures go on the screen. Players stand together (at a save
// sphere, at a door, behind the leader), so their tags would lie on one another: the nearest figure's tag keeps its
// place over the head, the others move up over it, or down where the screen ends. Pure rectangles, no allocation.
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

        /// <summary>Over the figure's head, kept on the screen by <see cref="Arrange"/>.</summary>
        public Rect Wanted;
        /// <summary>Where it goes clear of the others.</summary>
        public Rect Box;
        /// <summary>From the camera to the figure.</summary>
        public float Depth;
        /// <summary>The way up (negative) or down from <see cref="Wanted"/>, eased.</summary>
        public float Shift { get; private set; }
        /// <summary>There was a free place for it.</summary>
        public bool Placed { get; private set; }

        /// <summary>Moves toward the place found; a tag that appears is there at once.</summary>
        public void Step(float dt, bool appears)
        {
            float to = Box.y - Wanted.y;
            Shift = appears ? to : RemoteFigures.Ease(Shift, to, dt);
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
                while (at > 0 && tags[at - 1].Depth > t.Depth + DepthSlack) { tags[at] = tags[at - 1]; at--; }
                tags[at] = t;
            }
            for (int i = 0; i < tags.Count; i++)
            {
                var t = tags[i];
                t.Wanted = Clamp(t.Wanted, w, h);
                t.Box = t.Wanted;
                t.Placed = Slide(tags, i, taken, t, true, h) || Slide(tags, i, taken, t, false, h);
                if (!t.Placed) t.Box = t.Wanted;
            }
        }

        public static Rect Clamp(Rect r, float w, float h)
        {
            r.x = Mathf.Max(Pad, Mathf.Min(r.x, w - Pad - r.width));
            r.y = Mathf.Max(Pad, Mathf.Min(r.y, h - Pad - r.height));
            return r;
        }

        /// <summary>From its wanted place up (or down) past everything in the way; false at the screen's end.</summary>
        private static bool Slide(List<RemoteFigureTag> tags, int count, List<Rect> taken, RemoteFigureTag t, bool up, float h)
        {
            var box = t.Wanted;
            // each step passes one obstacle for good, so there are no more steps than obstacles
            for (int step = 0; step <= count + taken.Count; step++)
            {
                if (!InTheWay(tags, count, taken, box, out var other)) { t.Box = box; return true; }
                box.y = up ? other.yMin - Gap - box.height : other.yMax + Gap;
                if (up ? box.y < Pad : box.yMax > h - Pad) return false;
            }
            return false;
        }

        private static bool InTheWay(List<RemoteFigureTag> tags, int count, List<Rect> taken, in Rect box, out Rect other)
        {
            for (int i = 0; i < count; i++)
                if (tags[i].Placed && Near(box, tags[i].Box)) { other = tags[i].Box; return true; }
            for (int i = 0; i < taken.Count; i++)
                if (Near(box, taken[i])) { other = taken[i]; return true; }
            other = default;
            return false;
        }

        private static bool Near(in Rect a, in Rect b)
        {
            const float gap = Gap - 0.01f; // a tag put exactly a gap away is clear
            return a.xMin < b.xMax + gap && a.xMax > b.xMin - gap && a.yMin < b.yMax + gap && a.yMax > b.yMin - gap;
        }
    }
}
