#nullable enable
using UnityEngine;

namespace FFXU.Runtime.RoomMap
{
    /// <summary>
    /// The map's camera: it looks at <see cref="Target"/> from <see cref="Distance"/> away, turned by
    /// <see cref="Yaw"/> (degrees about the up axis; 0 looks along +z, which is then up on the screen) and
    /// tilted down by <see cref="Pitch"/> (degrees from level; 90 looks straight down).
    /// </summary>
    public struct MapPose
    {
        public Vector3 Target;
        public float Yaw, Pitch, Distance, Fov;

        public MapPose(Vector3 target, float yaw, float pitch, float distance, float fov)
        { Target = target; Yaw = yaw; Pitch = pitch; Distance = distance; Fov = fov; }

        public Quaternion Rotation => Quaternion.Euler(Pitch, Yaw, 0);
        public Vector3 Eye => Target - Rotation * Vector3.forward * Distance;

        /// <summary>World to view, Unity's camera convention (the view looks along -z).</summary>
        public Matrix4x4 View => Matrix4x4.Scale(new Vector3(1, 1, -1)) * Matrix4x4.TRS(Eye, Rotation, Vector3.one).inverse;

        public Matrix4x4 Projection(float aspect, float extent)
        {
            float near = Mathf.Max(1f, Distance * .04f), far = Distance + Mathf.Max(extent, 100f) * 3f + 500f;
            return Matrix4x4.Perspective(Fov, Mathf.Max(aspect, .01f), near, far);
        }

        /// <summary>Between two poses: the turn takes the short way round, the distance changes by ratio.</summary>
        public static MapPose Lerp(in MapPose a, in MapPose b, float t)
        {
            t = Mathf.Clamp01(t);
            return new MapPose(Vector3.Lerp(a.Target, b.Target, t), Mathf.LerpAngle(a.Yaw, b.Yaw, t), Mathf.Lerp(a.Pitch, b.Pitch, t),
                a.Distance <= 0 || b.Distance <= 0 ? Mathf.Lerp(a.Distance, b.Distance, t) : a.Distance * Mathf.Pow(b.Distance / a.Distance, t),
                Mathf.Lerp(a.Fov, b.Fov, t));
        }

        /// <summary>The distance at which a circle of <paramref name="radius"/> on the ground spans the picture's width.</summary>
        public static float DistanceForRadius(float radius, float fov) => radius / Mathf.Tan(fov * .5f * Mathf.Deg2Rad);

        /// <summary>
        /// The least distance from which all of <paramref name="bounds"/> is inside the picture, filling at most
        /// <paramref name="fill"/> of its width and height.
        /// </summary>
        public static float DistanceToFrame(Bounds bounds, float yaw, float pitch, float fov, float aspect, float fill = .86f)
        {
            var inverse = Quaternion.Inverse(Quaternion.Euler(pitch, yaw, 0));
            float ty = Mathf.Tan(fov * .5f * Mathf.Deg2Rad) * fill, tx = ty * aspect;
            float distance = 1;
            Vector3 e = bounds.extents;
            for (int i = 0; i < 8; i++)
            {
                var corner = new Vector3((i & 1) == 0 ? -e.x : e.x, (i & 2) == 0 ? -e.y : e.y, (i & 4) == 0 ? -e.z : e.z);
                var p = inverse * corner;
                distance = Mathf.Max(distance, Mathf.Max(Mathf.Abs(p.x) / tx, Mathf.Abs(p.y) / ty) - p.z);
            }
            return distance;
        }

        /// <summary>
        /// Where to look and from how far, so that all of <paramref name="points"/> sit inside the picture, centred,
        /// and fill <paramref name="fill"/> of its width or height.
        /// </summary>
        public static MapPose Frame(Vector3[] points, Vector3 centre, float yaw, float pitch, float fov, float aspect, float fill = .86f) =>
            Frame(points, centre, yaw, pitch, fov, aspect, new Rect(-fill, -fill, 2 * fill, 2 * fill));

        /// <summary>
        /// The same into a part of the picture: <paramref name="window"/> is in the picture's own measure (-1 to 1
        /// across and up). The points end up centred in the window and touch its sides or its top and bottom.
        /// The look point slides along the ground; the angles stay.
        /// </summary>
        public static MapPose Frame(Vector3[] points, Vector3 centre, float yaw, float pitch, float fov, float aspect, Rect window)
        {
            var inverse = Quaternion.Inverse(Quaternion.Euler(pitch, yaw, 0));
            var flat = Quaternion.Euler(0, yaw, 0);
            float ty = Mathf.Tan(fov * .5f * Mathf.Deg2Rad), tx = ty * aspect;
            float climb = Mathf.Max(Mathf.Sin(pitch * Mathf.Deg2Rad), .2f);
            float halfX = Mathf.Max(window.width * .5f, .05f), halfY = Mathf.Max(window.height * .5f, .05f);
            // far enough to start with that every point is in front of the eye
            float reach = 1;
            for (int i = 0; i < points.Length; i++) reach = Mathf.Max(reach, (points[i] - centre).magnitude);
            float distance = reach * (1 + 1 / Mathf.Min(tx * halfX, ty * halfY));
            // sliding changes the size a little and the distance the middle, so go round until both hold
            for (int round = 0; round < 12 && points.Length > 0; round++)
            {
                float left = float.MaxValue, right = float.MinValue, bottom = float.MaxValue, top = float.MinValue;
                for (int i = 0; i < points.Length; i++)
                {
                    var p = inverse * (points[i] - centre);
                    float depth = Mathf.Max(distance + p.z, distance * .02f), x = p.x / (depth * tx), y = p.y / (depth * ty);
                    left = Mathf.Min(left, x); right = Mathf.Max(right, x); bottom = Mathf.Min(bottom, y); top = Mathf.Max(top, y);
                }
                float sx = ((left + right) * .5f - window.center.x) * tx * distance, sy = ((bottom + top) * .5f - window.center.y) * ty * distance / climb;
                centre += flat * new Vector3(sx, 0, sy);
                distance = Mathf.Max(distance * Mathf.Max((right - left) / (2 * halfX), (top - bottom) / (2 * halfY)), 1);
            }
            return new MapPose(centre, yaw, pitch, distance, fov);
        }

        /// <summary>
        /// The room map's framing: the floor with the walls drawn around it (<paramref name="all"/>) inside
        /// <paramref name="window"/>, as long as the floor (<paramref name="floor"/>) still fills
        /// <paramref name="least"/> of the window's width or height. Walls that would make the floor smaller are
        /// context, not content: the floor is then framed at that least size and the walls run off the edge. The
        /// change from one to the other is gradual, so turning the map never makes it jump.
        /// </summary>
        public static MapPose FrameRoom(Vector3[] floor, Vector3[] all, Vector3 centre, float yaw, float pitch, float fov, float aspect, Rect window, float least = .7f)
        {
            var whole = Frame(all, centre, yaw, pitch, fov, aspect, window);
            if (floor.Length == 0) return whole;
            var inner = new Rect(0, 0, window.width * least, window.height * least) { center = window.center };
            var close = Frame(floor, centre, yaw, pitch, fov, aspect, inner);
            if (whole.Distance <= close.Distance) return whole;
            // the walls ask for more room than the floor can give up: go over to the floor's own framing
            float over = Mathf.Clamp01((whole.Distance / close.Distance - 1) / .25f);
            return new MapPose(Vector3.Lerp(whole.Target, close.Target, over), yaw, pitch, close.Distance, fov);
        }

        /// <summary>
        /// The yaw the room map opens at: <paramref name="near"/> (the minimap's own) unless turning the view lays
        /// the room's long side across the picture and so shows it at least <paramref name="gain"/> times larger.
        /// Of the two ways round that do, the one nearer <paramref name="near"/>, so the turn is small.
        /// <paramref name="aspect"/> is the free area's width over its height; the tilt shortens the room's depth
        /// on the screen, which is counted.
        /// </summary>
        public static float YawToFill(Vector3[] points, float pitch, float aspect, float near, float gain = 1.08f)
        {
            if (points.Length < 3) return near;
            float squash = Mathf.Sin(pitch * Mathf.Deg2Rad);
            float Need(float yaw)
            {
                float sin = Mathf.Sin(yaw * Mathf.Deg2Rad), cos = Mathf.Cos(yaw * Mathf.Deg2Rad);
                float left = float.MaxValue, right = float.MinValue, back = float.MaxValue, front = float.MinValue;
                for (int i = 0; i < points.Length; i++)
                {
                    float across = points[i].x * cos - points[i].z * sin, along = points[i].x * sin + points[i].z * cos;
                    left = Mathf.Min(left, across); right = Mathf.Max(right, across); back = Mathf.Min(back, along); front = Mathf.Max(front, along);
                }
                // how far back the camera must be: the wider of the two, in the free area's heights
                return Mathf.Max((right - left) / aspect, (front - back) * squash);
            }
            float best = near, least = Need(near), now = least;
            for (float yaw = 0; yaw < 180; yaw += 2)
            {
                float need = Need(yaw);
                if (need < least - 1e-4f) { least = need; best = yaw; }
            }
            if (now <= least * gain) return near;
            // the same view from the other side fills the picture as well: take the nearer
            float turn = Mathf.DeltaAngle(near, best), other = Mathf.DeltaAngle(near, best + 180);
            return near + (Mathf.Abs(turn) <= Mathf.Abs(other) ? turn : other);
        }

        /// <summary>The heading (the yaw that puts it up on the screen) of a direction on the ground.</summary>
        public static float Heading(Vector3 forward, float fallback)
        {
            forward.y = 0;
            return forward.sqrMagnitude < 1e-6f ? fallback : Mathf.Atan2(forward.x, forward.z) * Mathf.Rad2Deg;
        }
    }

    /// <summary>World points to the picture: pixels from its centre, x right and y up.</summary>
    public readonly struct MapProjector
    {
        private readonly Matrix4x4 _viewProjection;
        public readonly Vector2 Size;
        public MapProjector(in MapPose pose, Vector2 size, float extent)
        {
            Size = size;
            _viewProjection = pose.Projection(size.x / Mathf.Max(size.y, 1), extent) * pose.View;
        }
        public Matrix4x4 ViewProjection => _viewProjection;

        /// <summary>False behind the camera.</summary>
        public bool Project(Vector3 world, out Vector2 pixels)
        {
            var clip = _viewProjection * new Vector4(world.x, world.y, world.z, 1);
            if (clip.w <= 1e-3f) { pixels = default; return false; }
            pixels = new Vector2(clip.x / clip.w * Size.x * .5f, clip.y / clip.w * Size.y * .5f);
            return true;
        }
    }

    /// <summary>The room map's opening and closing: a linear clock and its eased value.</summary>
    public sealed class MapOpenState
    {
        public enum Phase { Closed, Opening, Open, Closing }
        public const float Duration = .32f;
        public Phase Current { get; private set; }
        /// <summary>0 closed (the minimap), 1 open (the room map).</summary>
        public float Progress { get; private set; }
        public float Eased => Ease(Progress);
        /// <summary>Anything but the minimap at rest: the map takes the player's input.</summary>
        public bool Active => Current != Phase.Closed;
        /// <summary>The game is held while the room map opens and stays open; it runs again as soon as it starts to close.</summary>
        public bool HoldsGame => Current == Phase.Opening || Current == Phase.Open;

        public static float Ease(float t)
        {
            t = Mathf.Clamp01(t);
            return t < .5f ? 4 * t * t * t : 1 - Mathf.Pow(-2 * t + 2, 3) * .5f;
        }

        public void Open() { if (Current != Phase.Open) Current = Phase.Opening; }
        public void Close() { if (Current != Phase.Closed) Current = Phase.Closing; }
        public void Toggle() { if (HoldsGame) Close(); else Open(); }
        /// <summary>Shut at once, with no animation (another screen took over).</summary>
        public void Reset() { Current = Phase.Closed; Progress = 0; }
        /// <summary>Puts the animation at a point (the picture checks' contact sheet).</summary>
        public void Seek(float progress)
        {
            Progress = Mathf.Clamp01(progress);
            Current = Progress <= 0 ? Phase.Closed : Progress >= 1 ? Phase.Open : Phase.Opening;
        }

        public void Advance(float seconds)
        {
            float step = Mathf.Max(seconds, 0) / Duration;
            if (Current == Phase.Opening)
            {
                Progress = Mathf.Min(1, Progress + step);
                if (Progress >= 1) Current = Phase.Open;
            }
            else if (Current == Phase.Closing)
            {
                Progress = Mathf.Max(0, Progress - step);
                if (Progress <= 0) Current = Phase.Closed;
            }
        }
    }

    /// <summary>
    /// Who holds the game while the room map is open. The native pause is one switch with several users (the Esc
    /// menu, the developer overlay, the room map), so one owner at a time: the map asks for the pause only when
    /// nobody has it, and gives it back only when it asked and no menu has taken over since. While a menu is up
    /// the map does nothing; when the menu goes, the map lets go of what it asked for (a second resume after the
    /// menu's own is harmless).
    /// </summary>
    public struct MapPauseClaim
    {
        public enum Action { None, Pause, Resume }
        private bool _mine, _foreign;
        /// <summary>The map asked for the pause and has not given it back.</summary>
        public bool Mine => _mine;

        /// <param name="want">The room map wants the game held.</param>
        /// <param name="menu">A menu that owns the pause is up.</param>
        /// <param name="paused">The game is parked already.</param>
        public Action Update(bool want, bool menu, bool paused)
        {
            if (menu) return Action.None;
            if (want)
            {
                if (_mine || _foreign) return Action.None;
                if (paused) { _foreign = true; return Action.None; }
                _mine = true;
                return Action.Pause;
            }
            _foreign = false;
            if (!_mine) return Action.None;
            _mine = false;
            return Action.Resume;
        }
    }
}
