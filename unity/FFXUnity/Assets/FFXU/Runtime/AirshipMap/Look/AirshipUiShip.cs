// FFXU (lane B463b round 2, airship-map-design): where the airship is on the NavMap room's board, and the course drawn
// from it. The game draws its own airship there (model f172, a small Fahrenheit) on the destination its own cursor is
// on, under its ring stack (f110) and the list's route arrow (f176): a probe of room 382 (2026-12-20) found no other
// ship. While our screen shows, the board holds the game's cursor where the list opened, so the ship stands still; when
// the board drives the game's cursor to a pick, the ship hops there row by row. The screen tags it, glides the tag over
// the hops (AirshipUiSpring) and draws the course from it to the place under the cursor. Pure: the tests feed it actors
// and points.
#nullable enable
using System;
using System.Collections.Generic;
using UnityEngine;

namespace FFXU.Runtime.AirshipMapLooks
{
    internal static class AirshipUiShip
    {
        /// <summary>The game's airship model on the NavMap board.</summary>
        internal const string Model = "f172";

        /// <summary>The ship's middle over the board (its drawn bounds' centre, field units, at the game's 0.12 scale).</summary>
        internal const float Height = 3f;

        /// <summary>The shown airship among <paramref name="actors"/>: its slot and its board point (field x and z, y
        /// <see cref="Height"/>). False when it is not there, hidden or faded out.</summary>
        internal static bool Find(IReadOnlyList<FFXU.Api.Actor>? actors, out ushort slot, out Vector3 at)
        {
            slot = 0;
            at = default;
            if (actors == null) return false;
            for (int i = 0; i < actors.Count; i++)
            {
                var a = actors[i];
                if (a == null || a.Hidden != 0 || !(a.Alpha > 0.01f) || !string.Equals(a.Model, Model, StringComparison.Ordinal)) continue;
                if (!float.IsFinite(a.Position.x) || !float.IsFinite(a.Position.z)) continue;
                slot = a.Slot;
                at = new Vector3(a.Position.x, Height, a.Position.z);
                return true;
            }
            return false;
        }
    }

    /// <summary>
    /// A critically damped spring on one value (the exact step, so any frame length is stable): the ship's tag glides
    /// over the game's row-by-row hops instead of jumping, and a new target mid-glide keeps the speed it has.
    /// </summary>
    internal struct AirshipUiSpring
    {
        public float Value, Velocity, Target;

        public void Snap(float v)
        {
            Value = Target = v;
            Velocity = 0f;
        }

        public void Step(float omega, float dt) => AirshipHopMath.Spring(ref Value, ref Velocity, Target, omega, dt);

        public bool Settled => Mathf.Abs(Value - Target) < 0.01f && Mathf.Abs(Velocity) < 0.05f;
    }

    /// <summary>The course from the airship to a place: a shallow arc bowed toward the screen's top, as a flight path is
    /// drawn on a chart.</summary>
    internal static class AirshipUiCourse
    {
        /// <summary>How far the arc bows off its chord, as a share of the chord's length.</summary>
        internal const float Bow = 0.16f;

        /// <summary>The arc's control point from <paramref name="a"/> to <paramref name="b"/> (panel units, y down): the
        /// chord's middle pushed off it by <paramref name="bow"/> of its length, on the side toward the screen's top
        /// (a level chord bows up).</summary>
        internal static Vector2 Control(Vector2 a, Vector2 b, float bow)
        {
            Vector2 d = b - a;
            float len = d.magnitude;
            if (!(len > 1e-3f)) return a;
            var n = new Vector2(-d.y, d.x) / len;
            if (n.y > 0f || (n.y == 0f && n.x < 0f)) n = -n;
            return (a + b) * 0.5f + n * (bow * len);
        }

        /// <summary>The arc's point at <paramref name="t"/> (0..1).</summary>
        internal static Vector2 At(Vector2 a, Vector2 c, Vector2 b, float t)
        {
            float u = 1f - t;
            return u * u * a + 2f * u * t * c + t * t * b;
        }

        /// <summary>How finely <see cref="Clip"/> looks for the arc on screen before it bisects the crossings: fine
        /// enough that an arc whose ends are several screens away still shows the stretch that crosses this one.</summary>
        private const int ClipSamples = 256;

        /// <summary>
        /// The part of the arc on screen (lane B572: an end off screen no longer hides the whole course): from
        /// <paramref name="t0"/> to <paramref name="t1"/> (0..1), its first and last points inside
        /// <paramref name="screen"/>, each crossing bisected to well under a pixel. An end on screen keeps its own t
        /// (0 or 1). False when no point of the arc is on screen.
        /// </summary>
        internal static bool Clip(Vector2 a, Vector2 c, Vector2 b, Rect screen, out float t0, out float t1)
        {
            int first = -1, last = -1;
            for (int i = 0; i <= ClipSamples; i++)
            {
                if (!screen.Contains(At(a, c, b, i / (float)ClipSamples))) continue;
                if (first < 0) first = i;
                last = i;
            }
            t0 = t1 = 0f;
            if (first < 0) return false;
            t0 = first == 0 ? 0f : Crossing(a, c, b, screen, (first - 1) / (float)ClipSamples, first / (float)ClipSamples);
            t1 = last == ClipSamples ? 1f : Crossing(a, c, b, screen, (last + 1) / (float)ClipSamples, last / (float)ClipSamples);
            return true;
        }

        /// <summary>The t, between one off screen and one on it, where the arc crosses the screen's edge (the inside
        /// side of it).</summary>
        private static float Crossing(Vector2 a, Vector2 c, Vector2 b, Rect screen, float tOut, float tIn)
        {
            for (int k = 0; k < 20; k++)
            {
                float m = (tOut + tIn) * 0.5f;
                if (screen.Contains(At(a, c, b, m))) tIn = m; else tOut = m;
            }
            return tIn;
        }

        /// <summary>Where the straight way from <paramref name="from"/> (on screen) to <paramref name="to"/> leaves
        /// <paramref name="screen"/>; <paramref name="to"/> itself when it is on screen.</summary>
        internal static Vector2 Exit(Rect screen, Vector2 from, Vector2 to)
        {
            if (screen.Contains(to)) return to;
            Vector2 d = to - from;
            float t = 1f;
            if (d.x > 0f) t = Mathf.Min(t, (screen.xMax - from.x) / d.x);
            else if (d.x < 0f) t = Mathf.Min(t, (screen.xMin - from.x) / d.x);
            if (d.y > 0f) t = Mathf.Min(t, (screen.yMax - from.y) / d.y);
            else if (d.y < 0f) t = Mathf.Min(t, (screen.yMin - from.y) / d.y);
            return from + d * Mathf.Max(0f, t);
        }

        /// <summary>
        /// Whether the course is drawn: both ends known (the ship found, the cursor's place in front of the camera), and,
        /// when both are in sight, far enough apart for a line between the ship's ring and the reticle. An end out of
        /// sight (off screen or under a panel) draws the course anyway, clipped, with an arrow at its edge (lane B572;
        /// before it, either end out of sight hid the whole course).
        /// </summary>
        internal static bool Wanted(bool shipKnown, bool placeKnown, bool shipInSight, bool placeInSight, Vector2 ship,
            Vector2 place, float gap)
        {
            if (!shipKnown || !placeKnown) return false;
            if (!shipInSight || !placeInSight) return true;
            return (place - ship).sqrMagnitude > gap * gap;
        }
    }
}
