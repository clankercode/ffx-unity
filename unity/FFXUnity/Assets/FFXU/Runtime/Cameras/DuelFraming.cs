// FFXU (lane B624, mp-duel-camera): a duel is seen from behind the player's own team, with everybody in the picture.
#nullable enable
using FFXU.Api;
using FFXU.Runtime.Battle.Ragdolls;
using FFXU.Runtime.UI.Battle;
using UnityEngine;
using Camera = UnityEngine.Camera;

namespace FFXU.Runtime.Cameras
{
    /// <summary>
    /// The drawn camera of a duel (<see cref="BattleSides"/>). The game's own battle camera is one fixed shot made for its
    /// party's side: both players of a duel saw it from behind team A, and whoever ran, was thrown or fell out of it stayed
    /// out. This one stands behind the viewer's team (<see cref="BattleSides.ViewerTeam"/>), a little to the side so that
    /// nobody hides anybody, turned to the other team, and never turns while the duel is fought. Each frame it finds the
    /// place nearest to the field from which every fighter and every part of a fallen one is in the picture clear of the
    /// HUD (<see cref="Comfort"/>), and glides there. What moves faster than it glides is never let out of
    /// <see cref="Limit"/>: then the camera is carried along, as far as that takes and no further.
    /// <para>It is a drawing only. It reads the decoded snapshot and the ragdolls, and sets the Unity camera; it calls
    /// nothing of the native library, not even the effects' cull bypass the other own cameras switch: the effect programs
    /// that bypass lets run draw random numbers, and the two games of a duel must stay the same.</para>
    /// <para>The free camera, a camera picked on the toolbar, a check's close-up and a scripted spell or overdrive
    /// camera go before it. <c>--duel-camera=off</c> leaves a run the game's camera.</para>
    /// </summary>
    internal static class DuelFraming
    {
        /// <summary>A part of the picture, in normalised device coordinates (-1..1).</summary>
        internal readonly struct Window
        {
            public readonly float Left, Right, Bottom, Top;
            public Window(float left, float right, float bottom, float top) { Left = left; Right = right; Bottom = bottom; Top = top; }
        }

        /// <summary>Where the fighters are kept: between the panels at the left and the turn order, over the command menu.</summary>
        internal static readonly Window Comfort = new(-.58f, .62f, -.40f, .62f);
        /// <summary>What nobody leaves, however fast.</summary>
        internal static readonly Window Limit = new(-.88f, .88f, -.80f, .86f);

        /// <summary>
        /// The view's turn from the line between the teams, its tilt down and its height, in degrees. On the duel ground
        /// this angle has all six side by side, more than half a body apart; at 24 one of the own team hides an opponent, and
        /// to the other side there is no angle without that.
        /// </summary>
        internal const float Aside = -38f, Down = 9f, Fov = 32f;
        /// <summary>A fighter's height and half width, and half the length of one that lies without a ragdoll.</summary>
        internal const float Tall = 21f, Wide = 7f, Lying = 12f;
        /// <summary>The room round a ragdoll's bones.</summary>
        internal const float BoneRoom = 4f;
        /// <summary>The camera comes no nearer to anybody than this.</summary>
        internal const float Nearest = 45f;
        /// <summary>
        /// How far from the middle of the field, and how high, anybody is followed: who is thrown out of the battle
        /// does not take the camera along.
        /// </summary>
        internal const float Farthest = 130f, Highest = 70f;
        /// <summary>Seconds of the glide away from the field, when more must be seen, and back.</summary>
        internal const float OutSeconds = .22f, BackSeconds = .8f;

        /// <summary>This run's <c>--duel-camera=on|off</c>.</summary>
        internal static readonly bool Enabled = UserSettings.Switch(GameSettings.Arg("duel-camera"), true);
        private static readonly bool Trace = GameSettings.Flag("duel-camera-trace");

        /// <summary>This camera drew the last frame.</summary>
        internal static bool Active { get; private set; }

        /// <summary>For the checks: bodies to frame, instead of <see cref="RagdollDirector.Instance"/>.</summary>
        internal static System.Collections.Generic.IReadOnlyList<RagdollBody>? BodiesForTest;
        /// <summary>For the checks: the battle's camera record, instead of the HUD's.</summary>
        internal static BattleCameras? CamerasForTest;

        /// <summary>Who must be seen: a place and the room round it (w).</summary>
        private static Vector4[] _points = new Vector4[256];
        private static Vector3 _eye, _speed, _middle; // the eye in the view's own axes
        private static Quaternion _turn = Quaternion.identity;
        private static bool _placed, _fought;
        private static int _team = BattleSides.NoTeam;

        internal static void Reset()
        {
            Active = _placed = _fought = false;
            _speed = Vector3.zero;
            _team = BattleSides.NoTeam;
            _worst = float.PositiveInfinity;
            _tracedActor = BattleView.NoActor;
            BodiesForTest = null;
            CamerasForTest = null;
        }

        /// <summary>Whether the duel's camera draws: a duel, the game's camera mode, and nothing else asked for.</summary>
        internal static bool Wanted(bool enabled, bool duel, bool gameMode, bool closeUp, bool picked) =>
            enabled && duel && gameMode && !closeUp && !picked;

        /// <summary>A camera of the battle's list is held (the toolbar's pick; with the toolbar off none is).</summary>
        private static bool Picked => BattleCameraBar.Enabled && UI.BattleHudView.Current?.Cameras is { Valid: true, InBattle: true, Auto: false };

        /// <summary>
        /// The game is showing a camera of an action, not an idle shot (<see cref="KoFraming.OwnShot"/>). Idle framing
        /// stays, including while somebody acts: an attack that does not take the camera must still be seen. A record
        /// that was never read is not a scripted shot (its <see cref="BattleCameras.Showing"/> starts at -1).
        /// </summary>
        private static bool ScriptedShot()
        {
            var cameras = CamerasForTest ?? UI.BattleHudView.Current?.Cameras;
            if (cameras is not { Valid: true, InBattle: true }) return false;
            if (cameras.Moving) return true;
            return cameras.Showing < 0 && BattleData.Shared.View.ActingActor != BattleView.NoActor;
        }

        /// <summary>
        /// Once a frame, after <see cref="StateView3D"/> has set the game's camera on <paramref name="camera"/>. False: not
        /// a duel's frame, and the camera is as it was. <paramref name="before"/>: the snapshot the characters are drawn
        /// blended from at <paramref name="alpha"/>, or null. No allocation.
        /// </summary>
        internal static bool Apply(Camera camera, Snapshot s, Snapshot? before, float alpha, float dt, bool gameMode, bool closeUp)
        {
            bool duel = s.World.Battle && BattleSides.IsDuel;
            if (!duel) { if (_team != BattleSides.NoTeam) Reset(); return false; }
            if (!Wanted(Enabled, duel, gameMode, closeUp, Picked)) { Active = _placed = false; return false; }
            // a spell, summon or overdrive camera is the game's: leave what StateView3D just set, and snap back to the
            // idle framing once that shot is over (the eye from before the spell is not where the fighters are now)
            if (ScriptedShot()) { Active = _placed = false; return false; }

            var view = BattleData.Shared.View;
            int team = BattleSides.ViewerTeam;
            if (team != _team) { _team = team; _fought = _placed = false; }
            int count = Gather(s, before, alpha, view, team, out Vector3 mine, out Vector3 theirs, out bool both);
            // the line between the teams is taken from where they stand before the first turn, and then kept: the view
            // never turns with somebody who runs
            if (!_fought)
            {
                if (!both || !Facing(mine, theirs, out var turn)) { Active = _placed = false; return false; }
                _turn = turn;
                _middle = (mine + theirs) * .5f;
                _placed = false;
                _fought = view.ActingActor != BattleView.NoActor || s.Menus.BattleWindow != 0;
            }

            camera.fieldOfView = Fov;
            var projection = Viewport.Projection(Viewport.Current, Fov * Mathf.Deg2Rad, 1, Vector2.zero, 0,
                camera.nearClipPlane, camera.farClipPlane);
            var half = new Vector2(1 / projection.m00, 1 / projection.m11);
            if (count > 0)
            {
                ToView(_turn, _points, count);
                var to = Place(_points, count, half, Comfort);
                _eye = _placed ? Glide(_eye, to, ref _speed, dt) : to;
                if (!_placed) _speed = Vector3.zero;
                _eye = Keep(_eye, _points, count, half, Limit);
                _placed = true;
            }
            if (!_placed) { Active = false; return false; }
            camera.transform.SetPositionAndRotation(_turn * _eye, _turn);
            camera.projectionMatrix = projection;
            Active = true;
            if (Trace) TraceTurn(view, count, half);
            if (Shots != null) Shoot(s.Update, view);
            return true;
        }

        // ---- who must be seen ----

        /// <summary>
        /// Every duelist as drawn this frame, into <see cref="_points"/> (world space), and where the two teams stand.
        /// </summary>
        private static int Gather(Snapshot s, Snapshot? before, float alpha, BattleView view, int team, out Vector3 mine, out Vector3 theirs, out bool both)
        {
            mine = theirs = Vector3.zero;
            int own = 0, others = 0, n = 0;
            var bodies = BodiesForTest ?? RagdollDirector.Instance?.Bodies;
            for (int i = 0; i < s.Battlers.Count; i++)
            {
                var b = s.Battlers[i];
                int side = BattleSides.TeamOf(b.Index);
                if (side == BattleSides.NoTeam || !b.Exists || UI.BattleHudView.ActorOf(s, b.Index) is not { } a) continue;
                // a revive is drawn at the fall, then running back: Return writes that place after this camera, so until
                // it has, the get-up is at LiePoint. The home slot is empty until HandBack.
                var back = bodies != null ? ReturningOf(bodies, b.Index) : null;
                var stood = back != null ? ReturnPlace(back) : default;
                bool atBody = back != null && BattlerPoints.Finite(stood);
                var at = atBody ? stood : GameStateView.FieldPoint(Drawn(a, before, alpha));
                if (!BattlerPoints.Finite(at)) continue;
                if (side == team) { mine += at; own++; } else { theirs += at; others++; }
                if (atBody)
                {
                    Add(ref n, at, Wide);
                    Add(ref n, at + Vector3.up * Tall, Wide);
                    continue;
                }
                if (bodies != null && Falls(bodies, b.Index)) continue; // its body is seen, not the place it fell from
                float wide = b.Dead ? Lying : Wide, tall = Tall;
                // a leap moves the bones and not always the place: the head is asked too, once it is over a standing one
                if (view.Find(b.Index) is { HasHead: true } h)
                {
                    var head = GameStateView.FieldPoint(new Vector3(h.HeadX, h.HeadY, h.HeadZ));
                    if (BattlerPoints.Finite(head) && head.y - at.y > Tall) tall = head.y - at.y + 3;
                }
                Add(ref n, at, wide);
                Add(ref n, at + Vector3.up * tall, wide);
            }
            both = own > 0 && others > 0;
            if (own > 0) mine /= own;
            if (others > 0) theirs /= others;
            if (bodies != null)
            {
                int parts = KoFraming.Gather(bodies);
                for (int i = 0; i < parts; i++) if (BattlerPoints.Finite(KoFraming.Points[i])) Add(ref n, KoFraming.Points[i], BoneRoom);
            }
            return n;
        }

        /// <summary>
        /// Where a reviving fighter is drawn. <see cref="RagdollDirector"/> writes <see cref="StateView3D.BodyOverride.RootPosition"/>
        /// in <c>BeforeActors</c>, after this camera, so a place it has already written (the last frame) is used, and
        /// <see cref="RagdollBody.LiePoint"/> until then.
        /// </summary>
        internal static Vector3 ReturnPlace(RagdollBody body)
        {
            var root = body.Over.RootPosition;
            if (body.Progress > 0f && BattlerPoints.Finite(root)) return root;
            return body.LiePoint;
        }

        private static RagdollBody? ReturningOf(System.Collections.Generic.IReadOnlyList<RagdollBody> bodies, int battler)
        {
            for (int i = 0; i < bodies.Count; i++)
                if (bodies[i].Battler == battler && bodies[i].Returning) return bodies[i];
            return null;
        }

        private static bool Falls(System.Collections.Generic.IReadOnlyList<RagdollBody> bodies, int battler)
        {
            for (int i = 0; i < bodies.Count; i++)
                if (bodies[i].Battler == battler && bodies[i].Limp && bodies[i].Rig is { Broken: null }) return true;
            return false;
        }

        /// <summary>
        /// Blended as the models are, without <see cref="GameStateView.Actors"/>: that list is made once a frame, by the
        /// camera that is placed here.
        /// </summary>
        private static Vector3 Drawn(Actor a, Snapshot? before, float alpha)
        {
            if (before != null)
                for (int i = 0; i < before.Actors.Count; i++)
                    if (before.Actors[i].Slot == a.Slot && before.Actors[i].Id == a.Id)
                        return Vector3.Lerp(before.Actors[i].Position, a.Position, alpha);
            return a.Position;
        }

        private static void Add(ref int n, Vector3 at, float room)
        {
            if (_fought) at = Within(at, _middle);
            if (n == _points.Length) System.Array.Resize(ref _points, n * 2);
            _points[n++] = new Vector4(at.x, at.y, at.z, room);
        }

        /// <summary><paramref name="at"/>, or the nearest place to it that is still followed.</summary>
        internal static Vector3 Within(Vector3 at, Vector3 middle)
        {
            var off = at - middle;
            float high = Mathf.Clamp(off.y, -Highest, Highest);
            off.y = 0;
            off = Vector3.ClampMagnitude(off, Farthest);
            return middle + new Vector3(off.x, high, off.z);
        }

        // ---- the view ----

        /// <summary>How the camera behind <paramref name="mine"/> is turned to see <paramref name="theirs"/>; false: they stand in one place.</summary>
        internal static bool Facing(Vector3 mine, Vector3 theirs, out Quaternion turn)
        {
            var ahead = theirs - mine;
            ahead.y = 0;
            turn = Quaternion.identity;
            if (!(ahead.sqrMagnitude > 100)) return false;
            turn = Quaternion.Euler(Down, Mathf.Atan2(ahead.x, ahead.z) * Mathf.Rad2Deg + Aside, 0);
            return true;
        }

        /// <summary>The points in the axes of a view turned <paramref name="turn"/>, in place.</summary>
        internal static void ToView(Quaternion turn, Vector4[] points, int count)
        {
            var into = Quaternion.Inverse(turn);
            for (int i = 0; i < count; i++)
            {
                var at = into * new Vector3(points[i].x, points[i].y, points[i].z);
                points[i] = new Vector4(at.x, at.y, at.z, points[i].w);
            }
        }

        /// <summary>
        /// What the points ask of the eye. At depth z the window is z times its tangents wide, so each edge is a straight
        /// line in the eye's place and only the outermost point of each counts.
        /// </summary>
        private readonly struct Needs
        {
            private readonly float _left, _right, _bottom, _top, _l, _r, _b, _t;
            /// <summary>The nearest to the field (the greatest depth) the eye may be.</summary>
            public readonly float Depth;

            public Needs(Vector4[] points, int count, Vector2 half, in Window w)
            {
                _l = w.Left * half.x; _r = w.Right * half.x; _b = w.Bottom * half.y; _t = w.Top * half.y;
                _left = _bottom = float.PositiveInfinity;
                _right = _top = float.NegativeInfinity;
                float nearest = float.PositiveInfinity;
                for (int i = 0; i < count; i++)
                {
                    var p = points[i];
                    _right = Mathf.Max(_right, p.x + p.w - _r * p.z);
                    _left = Mathf.Min(_left, p.x - p.w - _l * p.z);
                    _top = Mathf.Max(_top, p.y + p.w * .25f - _t * p.z);
                    _bottom = Mathf.Min(_bottom, p.y - p.w * .25f - _b * p.z);
                    nearest = Mathf.Min(nearest, p.z);
                }
                Depth = Mathf.Min(nearest - Nearest, Mathf.Min((_left - _right) / (_r - _l), (_bottom - _top) / (_t - _b)));
            }

            public (float From, float To) Across(float depth) => (_right + _r * depth, _left + _l * depth);
            public (float From, float To) Up(float depth) => (_top + _t * depth, _bottom + _b * depth);
        }

        /// <summary>
        /// The place nearest to the field that has every point (<see cref="ToView"/>) inside <paramref name="window"/>, in
        /// the middle of what is free. <paramref name="half"/>: the tangents of half the view.
        /// </summary>
        internal static Vector3 Place(Vector4[] points, int count, Vector2 half, in Window window)
        {
            var needs = new Needs(points, count, half, window);
            var (x0, x1) = needs.Across(needs.Depth);
            var (y0, y1) = needs.Up(needs.Depth);
            return new Vector3((x0 + x1) * .5f, (y0 + y1) * .5f, needs.Depth);
        }

        /// <summary><paramref name="eye"/>, moved by as little as keeps every point inside <paramref name="window"/>.</summary>
        internal static Vector3 Keep(Vector3 eye, Vector4[] points, int count, Vector2 half, in Window window)
        {
            var needs = new Needs(points, count, half, window);
            float depth = Mathf.Min(eye.z, needs.Depth);
            var (x0, x1) = needs.Across(depth);
            var (y0, y1) = needs.Up(depth);
            return new Vector3(Mathf.Clamp(eye.x, x0, Mathf.Max(x0, x1)), Mathf.Clamp(eye.y, y0, Mathf.Max(y0, y1)), depth);
        }

        /// <summary>One frame of the glide.</summary>
        internal static Vector3 Glide(Vector3 eye, Vector3 to, ref Vector3 speed, float dt) =>
            dt <= 0 ? eye : Vector3.SmoothDamp(eye, to, ref speed, to.z < eye.z ? OutSeconds : BackSeconds, float.PositiveInfinity, Mathf.Min(dt, .1f));

        // ---- for the checks ----

        /// <summary><c>--duel-camera-shots=DIR</c>: a picture of what is drawn, four a second, named by update and who acts.</summary>
        private static readonly string? Shots = GameSettings.Arg("duel-camera-shots");
        private static double _shotAt;

        private static void Shoot(uint update, BattleView view)
        {
            double now = Time.realtimeSinceStartupAsDouble;
            if (now < _shotAt) return;
            _shotAt = now + .25;
            string dir = System.IO.Path.Combine(Paths.Data, Shots!);
            System.IO.Directory.CreateDirectory(dir);
            string acting = view.ActingActor == BattleView.NoActor ? "wait" : "act" + view.ActingActor;
            ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(dir, $"{(_team == BattleSides.TeamB ? "B" : "A")}-{update:000000}-{acting}.png"));
        }

        private static float _worst = float.PositiveInfinity;
        private static int _tracedActor = BattleView.NoActor;

        /// <summary>The least room between a point and the picture's edge now (1: the middle, 0: the edge).</summary>
        internal static float Room(Vector3 eye, Vector4[] points, int count, Vector2 half)
        {
            float room = float.PositiveInfinity;
            for (int i = 0; i < count; i++)
            {
                float z = points[i].z - eye.z;
                if (z <= 0) return -1;
                room = Mathf.Min(room, 1 - Mathf.Max(Mathf.Abs(points[i].x - eye.x) / (half.x * z), Mathf.Abs(points[i].y - eye.y) / (half.y * z)));
            }
            return room;
        }

        /// <summary><c>--duel-camera-trace</c>: a line for each action and each wait, with the least room anybody had in it.</summary>
        private static void TraceTurn(BattleView view, int count, Vector2 half)
        {
            if (view.ActingActor != _tracedActor)
            {
                if (_worst <= 1)
                    Debug.Log(System.FormattableString.Invariant(
                        $"ffx duel camera: team {(_team == BattleSides.TeamB ? "B" : "A")}, acting {(_tracedActor == BattleView.NoActor ? -1 : _tracedActor)}: least room {_worst:F3}, eye {_turn * _eye:F1}"));
                _tracedActor = view.ActingActor;
                _worst = float.PositiveInfinity;
            }
            _worst = Mathf.Min(_worst, Room(_eye, _points, count, half));
        }
    }
}
