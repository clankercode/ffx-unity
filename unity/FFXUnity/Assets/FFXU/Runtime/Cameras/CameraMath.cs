// FFXU (lane B26, ops-cameras): the camera modes' arithmetic, kept free of Unity objects so the EditMode tests take it.
#nullable enable
using System;
using UnityEngine;

namespace FFXU.Runtime.Cameras
{
    /// <summary>The camera modes, in the operations menu's order.</summary>
    public enum CameraMode { Game, Free, Third, First }

    /// <summary>
    /// The pure parts of the camera modes: when the game's camera wins, how the player's input is turned into the game
    /// camera's frame, and how the third-person camera is kept clear of walls.
    /// </summary>
    public static class CameraMath
    {
        public static readonly string[] Names = { "Game", "Free", "Third person", "First person" };

        /// <summary>
        /// Lane B221: a mode's name as a command line gives it (<c>--camera=game|free|third|first</c>, any case, the
        /// number as the operations menu orders them, or <c>1st</c>/<c>3rd</c>); null for anything else.
        /// </summary>
        public static CameraMode? ParseMode(string? text)
        {
            switch ((text ?? "").Trim().ToLowerInvariant())
            {
                case "game": return CameraMode.Game;
                case "free": return CameraMode.Free;
                case "third": case "3rd": case "third-person": return CameraMode.Third;
                case "first": case "1st": case "first-person": return CameraMode.First;
            }
            return int.TryParse(text, out int at) && at >= 0 && at < Names.Length ? (CameraMode?)at : null;
        }

        // ---- the suspend rules ------------------------------------------------------------------------------------------

        /// <summary>What the frame shows that a camera mode must give way to (the game's camera wins).</summary>
        public struct Scene
        {
            /// <summary>A battle runs (its transition included).</summary>
            public bool Battle;
            /// <summary>The player has the control in the field (no event, cutscene or dialogue holds it).</summary>
            public bool PlayerControl;
            /// <summary>A menu is up: the game's own (field menu, shops, sphere grid, save screens) or FFXU's (Esc menu,
            /// room map).</summary>
            public bool Menu;
            /// <summary>A full-screen movie shows.</summary>
            public bool Movie;
            /// <summary>The room is drawn in 3D (not a pre-rendered 2D background, whose layers only fit the game's view).</summary>
            public bool Scene3d;
            /// <summary>The room changes or loads.</summary>
            public bool Loading;
            /// <summary>The game has a party leader on the field to follow.</summary>
            public bool Leader;
        }

        /// <summary>
        /// The mode drawn for <paramref name="asked"/>: Free always (drawn, though held only as FreeCamPause says);
        /// Third and First give way to
        /// the game's camera in battles, cutscenes and other scenes without the player's control, movies, menus, rooms
        /// drawn in 2D and room changes, and with no leader to follow.
        /// </summary>
        public static CameraMode Effective(CameraMode asked, in Scene s) => Effective(asked, s, false);

        /// <summary>
        /// The same with the camera lock (lane B41, Tab): <paramref name="locked"/> keeps Third and First through
        /// cutscenes and talks (no player control). What can't be drawn from the player's own camera still wins: a
        /// battle (its own stage and cameras), a movie (full screen), a menu (full screen, or one that holds the
        /// input), a 2D room (its pictures fit only the game's view), a room change (nothing to draw yet) and no
        /// leader (nobody to follow).
        /// </summary>
        public static CameraMode Effective(CameraMode asked, in Scene s, bool locked)
        {
            if (asked is CameraMode.Game or CameraMode.Free) return asked;
            bool gameWins = s.Battle || (!s.PlayerControl && !locked) || s.Menu || s.Movie || !s.Scene3d || s.Loading || !s.Leader;
            return gameWins ? CameraMode.Game : asked;
        }

        /// <summary>
        /// Lane B110: whether the game's field-effect camera-frustum cull (<c>pppCheckViewCylinder</c>) should be
        /// bypassed for <paramref name="drawn"/>. On for every FFXU camera mode (Third, First, Free) unless disabled
        /// (<c>--game-camera-cull</c> or <c>--no-vfx-cull-bypass</c>), and always off in <see cref="CameraMode.Game"/>
        /// so the game's own visibility test stays untouched.
        /// </summary>
        public static bool BypassVfxCull(CameraMode drawn, bool disabled) => BypassVfxCull(drawn, disabled, false);

        /// <summary>
        /// Lane B462: the same rule, counting the drawn camera rather than the mode: in <see cref="CameraMode.Game"/> the
        /// drawn camera is the game's own unless <see cref="KoFraming"/> moves it (<paramref name="framingMoves"/>: it
        /// steps back and widens to keep a KO'd body in view). Then the game's camera-attached effects (the underwater
        /// dome, rain, sand) must follow the drawn camera as they do in Free mode (<see cref="SendDrawnCamera"/>), or
        /// they sit in front of it, a body's length away.
        /// </summary>
        public static bool BypassVfxCull(CameraMode drawn, bool disabled, bool framingMoves) =>
            !disabled && (drawn != CameraMode.Game || framingMoves);

        /// <summary>
        /// Lane B462: whether the drawn camera's view is sent to the game for its camera-attached effects (B393's own
        /// effects camera): whenever the cull is bypassed for it and the own camera is not switched off.
        /// </summary>
        public static bool SendDrawnCamera(CameraMode drawn, bool cullDisabled, bool ownCameraDisabled, bool framingMoves) =>
            !ownCameraDisabled && BypassVfxCull(drawn, cullDisabled, framingMoves);

        /// <summary>
        /// Lane B393 (desert-sand): builds the 4x4 row-vector view matrix (<c>g_pppCameraMatrix</c>, <c>0x0230ff60</c>,
        /// matching <c>MsCameraMatrix</c>) in FFX field coordinates (<c>(x, -y, z)</c> from Unity world space) for a
        /// drawn Unity camera at <paramref name="unityEye"/> looking along <paramref name="unityForward"/> with up
        /// <paramref name="unityUp"/>. Written into <paramref name="dst"/> (16 floats, row-major); returns false if any
        /// input is non-finite or degenerate.
        /// </summary>
        public static bool BuildFieldViewMatrix(Vector3 unityEye, Vector3 unityForward, Vector3 unityUp, float[] dst)
        {
            if (dst == null || dst.Length < 16) return false;
            if (!Finite(unityEye) || !Finite(unityForward) || !Finite(unityUp)) return false;
            var eye = new Vector3(unityEye.x, -unityEye.y, unityEye.z);
            var d = new Vector3(unityForward.x, -unityForward.y, unityForward.z);
            float dLenSq = d.sqrMagnitude;
            if (!(dLenSq > 1e-8f)) return false;
            d /= Mathf.Sqrt(dLenSq);
            var up = new Vector3(unityUp.x, -unityUp.y, unityUp.z);
            var c = Vector3.Cross(d, up);
            float cLenSq = c.sqrMagnitude;
            if (!(cLenSq > 1e-8f)) return false;
            c /= Mathf.Sqrt(cLenSq);
            var e = Vector3.Cross(d, c);
            float eLenSq = e.sqrMagnitude;
            if (!(eLenSq > 1e-8f)) return false;
            e /= Mathf.Sqrt(eLenSq);
            dst[0] = c.x; dst[1] = e.x; dst[2] = d.x; dst[3] = 0f;
            dst[4] = c.y; dst[5] = e.y; dst[6] = d.y; dst[7] = 0f;
            dst[8] = c.z; dst[9] = e.z; dst[10] = d.z; dst[11] = 0f;
            dst[12] = -Vector3.Dot(eye, c);
            dst[13] = -Vector3.Dot(eye, e);
            dst[14] = -Vector3.Dot(eye, d);
            dst[15] = 1f;
            return true;
        }

        private static bool Finite(Vector3 v) => float.IsFinite(v.x) && float.IsFinite(v.y) && float.IsFinite(v.z);

        /// <summary>
        /// Whether the cursor is locked to the view (the mouse turns the camera) in Third and First person (lane B41):
        /// only while the mode has the input, and, with the camera lock off, not while something on the screen takes
        /// a click (a choice window, the cloister skip's offer, an input dialog). With the lock on the cursor stays
        /// locked and keys answer.
        /// </summary>
        public static bool CursorLocked(bool hasInput, bool locked, bool clickable) => hasInput && (locked || !clickable);

        /// <summary>
        /// Resuming waits until the scene has let go for <paramref name="settle"/> seconds (the control comes and goes
        /// for a frame at a room change); suspending is immediate. Returns the mode to draw now; <paramref name="clearSince"/>
        /// keeps when the scene last stopped holding the mode (-1 while it holds it).
        /// </summary>
        public static CameraMode Settled(CameraMode asked, CameraMode effective, double now, double settle, ref double clearSince)
        {
            if (effective != asked) { clearSince = -1; return effective; }
            if (asked is CameraMode.Game or CameraMode.Free) { clearSince = now; return asked; }
            if (clearSince < 0) clearSince = now;
            return now - clearSince >= settle ? asked : CameraMode.Game;
        }

        // ---- the input turn ---------------------------------------------------------------------------------------------

        /// <summary>A direction on the ground (x and z of <paramref name="v"/>), of length 1; zero when it has none.</summary>
        public static Vector2 Flat(Vector3 v)
        {
            var f = new Vector2(v.x, v.z);
            return f.sqrMagnitude > 1e-8f ? f.normalized : Vector2.zero;
        }

        /// <summary>
        /// The turn that takes a direction given in the view's frame (x right, y forward on the screen) into the game
        /// camera's: the game steers by its own camera, so "forward" pressed with the view looking along
        /// <paramref name="viewForward"/> must reach the game as the direction that moves the character that way. Each
        /// camera is given by its forward and right on the ground (Unity's x and z, as the cameras' transforms give them,
        /// so no handedness is assumed). (x', y') = (T.x x + T.y y, T.z x + T.w y). The identity when one is missing.
        /// </summary>
        public static Vector4 TurnFor(Vector2 viewForward, Vector2 viewRight, Vector2 gameForward, Vector2 gameRight)
        {
            if (viewForward == Vector2.zero || gameForward == Vector2.zero || viewRight == Vector2.zero || gameRight == Vector2.zero)
                return new Vector4(1, 0, 0, 1);
            // a pressed (x, y) means the ground direction x viewRight + y viewForward; written in the game camera's
            // frame its components are the dot products with the game's right and forward (both of length 1 and at a
            // right angle on the ground)
            return new Vector4(Vector2.Dot(viewRight, gameRight), Vector2.Dot(viewForward, gameRight),
                Vector2.Dot(viewRight, gameForward), Vector2.Dot(viewForward, gameForward));
        }

        /// <summary>As above, for cameras whose right is their forward turned a quarter clockwise seen from above (as
        /// Unity's, y up: on the ground (x, z), right = (forward.y, -forward.x)).</summary>
        public static Vector4 TurnFor(Vector2 viewForward, Vector2 gameForward) =>
            TurnFor(viewForward, new Vector2(viewForward.y, -viewForward.x), gameForward, new Vector2(gameForward.y, -gameForward.x));

        /// <summary>The direction pressed as the turn gives it (x right, y forward).</summary>
        public static Vector2 Apply(Vector4 turn, Vector2 v) => new Vector2(turn.x * v.x + turn.y * v.y, turn.z * v.x + turn.w * v.y);

        /// <summary>
        /// Four direction bits (up 1, down 2, left 4, right 8: the arrows, or the XInput d-pad) turned, then taken to the
        /// nearest of the eight directions, since the game reads them as a d-pad. Opposite bits held together cancel, as
        /// a d-pad's do; nothing pressed (or all cancelled) stays as it was.
        /// </summary>
        public static int TurnDirections(int bits, Vector4 turn)
        {
            var v = new Vector2(((bits & 8) != 0 ? 1 : 0) - ((bits & 4) != 0 ? 1 : 0), ((bits & 1) != 0 ? 1 : 0) - ((bits & 2) != 0 ? 1 : 0));
            if (v == Vector2.zero) return bits;
            var t = Apply(turn, v);
            if (t.sqrMagnitude < 1e-6f) return 0;
            // eighths of a turn, anticlockwise from right
            int octant = ((int)Mathf.Round(Mathf.Atan2(t.y, t.x) / (Mathf.PI / 4)) % 8 + 8) % 8;
            return Octants[octant];
        }
        // right, up-right, up, up-left, left, down-left, down, down-right
        private static readonly int[] Octants = { 8, 9, 1, 5, 4, 6, 2, 10 };

        /// <summary>The left stick (XInput: x right, y up) turned; its length kept, within the axis' range.</summary>
        public static void TurnStick(ref short x, ref short y, Vector4 turn)
        {
            if (x == 0 && y == 0) return;
            var t = Apply(turn, new Vector2(x, y));
            // a turn is a rotation (length 1); a diagonal may pass the square's corner, so clamp each axis
            x = (short)Mathf.Clamp(Mathf.RoundToInt(t.x), -32768, 32767);
            y = (short)Mathf.Clamp(Mathf.RoundToInt(t.y), -32768, 32767);
        }

        /// <summary>The angle in degrees between where a character walked and the view's forward, both on the ground.</summary>
        public static float WalkAngle(Vector3 walked, Vector3 viewForward)
        {
            Vector2 a = Flat(walked), b = Flat(viewForward);
            if (a == Vector2.zero || b == Vector2.zero) return 180;
            return Vector2.Angle(a, b);
        }

        // ---- the leader's heading (lane B39) -----------------------------------------------------------------------------

        /// <summary>
        /// The game's direction (radians, as <c>Ch_SetDir</c> takes it) that faces a view at <paramref name="viewYaw"/>
        /// (Unity's degrees about y; 0 looks along +z). A character walks at its direction θ along field (cos θ, sin θ),
        /// which is Unity's (x, z) (<see cref="GameStateView.FieldPoint"/> keeps x and z), and the view looks along
        /// (sin ψ, cos ψ): θ = 90° − ψ, wrapped to (−π, π].
        /// </summary>
        public static float HeadingForViewYaw(float viewYaw) => WrapRadians((90f - viewYaw) * Mathf.Deg2Rad);

        /// <summary>The view's yaw (degrees) that looks where the game's direction <paramref name="heading"/> faces.</summary>
        public static float ViewYawForHeading(float heading) => 90f - heading * Mathf.Rad2Deg;

        /// <summary>The ground direction (Unity's x, z) the game's direction <paramref name="heading"/> faces.</summary>
        public static Vector2 HeadingDirection(float heading) => new Vector2(Mathf.Cos(heading), Mathf.Sin(heading));

        /// <summary>The angle in (−π, π].</summary>
        public static float WrapRadians(float a)
        {
            if (float.IsNaN(a) || float.IsInfinity(a)) return 0;
            float r = a % (2 * Mathf.PI);
            if (r <= -Mathf.PI) r += 2 * Mathf.PI;
            else if (r > Mathf.PI) r -= 2 * Mathf.PI;
            return r;
        }

        /// <summary>The angle in degrees between two of the game's directions.</summary>
        public static float HeadingGap(float a, float b) => Mathf.Abs(WrapRadians(a - b)) * Mathf.Rad2Deg;

        /// <summary>
        /// The First person eye bone: the highest of the first <paramref name="count"/> <paramref name="heights"/> whose
        /// element the drawn skin follows (<paramref name="used"/>); -1 when none is. The game's skeleton also has elements
        /// no skin follows (attach and effect points: Tidus's element 111 stands 6 units above his skull), so the highest of
        /// all put the eye about a foot above his eyes (owner, 2026-12-05).
        /// </summary>
        public static int HighestUsedBone(float[] heights, int count, bool[] used)
        {
            int at = -1;
            float best = float.NegativeInfinity;
            for (int i = 0; i < count && i < heights.Length && i < used.Length; i++)
                if (used[i] && heights[i] > best) { best = heights[i]; at = i; }
            return at;
        }

        /// <summary>Whether element <paramref name="i"/> counts for the leader's size: every element while the skin is not
        /// known (<paramref name="used"/> null), otherwise only those the drawn skin follows (lane B41).</summary>
        public static bool Counts(bool[]? used, int i) => used == null || i < used.Length && used[i];

        // ---- the third-person camera ------------------------------------------------------------------------------------

        /// <summary>Where a camera at <paramref name="yaw"/> and <paramref name="pitch"/> (degrees; pitch above the
        /// horizon looks down) sits <paramref name="distance"/> from <paramref name="pivot"/>.</summary>
        public static Vector3 Orbit(Vector3 pivot, float yaw, float pitch, float distance) =>
            pivot - Quaternion.Euler(pitch, yaw, 0) * Vector3.forward * distance;

        /// <summary>
        /// The camera pulled in along the boom from <paramref name="pivot"/> to <paramref name="wanted"/> so it stays
        /// clear of the room's walls. <paramref name="floor"/> answers, for a point's x and z, how far it is outside the
        /// walkable floor (0 on it) and the floor's height there. The walls stand at the floor's edge, so the boom may
        /// reach <paramref name="margin"/> past the edge and no further; and it stays <paramref name="above"/> over the
        /// floor below it. <paramref name="least"/> is the shortest the boom gets.
        /// </summary>
        public static Vector3 ClampBoom(Vector3 pivot, Vector3 wanted, Func<float, float, Vector2> floor, float margin, float above, float least, int steps = 24)
        {
            var boom = wanted - pivot;
            float length = boom.magnitude;
            if (length < 1e-4f) return wanted;
            var dir = boom / length;
            float allowed = length;
            for (int i = 1; i <= steps; i++)
            {
                float at = length * i / steps;
                var p = pivot + dir * at;
                if (floor(p.x, p.z).x > margin) { allowed = length * (i - 1) / steps; break; }
            }
            allowed = Mathf.Max(Mathf.Min(allowed, length), Mathf.Min(least, length));
            var result = pivot + dir * allowed;
            var below = floor(result.x, result.z);
            if (below.x <= margin && result.y < below.y + above) result.y = below.y + above;
            return result;
        }

        /// <summary>Exponential smoothing: how far to move towards a target this frame for a time constant of
        /// <paramref name="seconds"/> (0: at once).</summary>
        public static float Follow(float dt, float seconds) => seconds <= 0 ? 1 : 1 - Mathf.Exp(-Mathf.Max(0, dt) / seconds);
    }
}
