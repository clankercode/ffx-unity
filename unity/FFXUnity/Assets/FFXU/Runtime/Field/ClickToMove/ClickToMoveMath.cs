#nullable enable
using System;
using System.Collections.Generic;
using FFXU.Interop;
using FFXU.Runtime.Cameras;
using FFXU.Runtime.RoomMap;
using UnityEngine;

namespace FFXU.Runtime.Field.ClickToMove
{
    /// <summary>Why an active click-to-move walk stopped.</summary>
    public enum WalkCancelReason
    {
        None = 0,
        Arrived,
        KeyInput,
        StickInput,
        PadButton,
        MenuOpened,
        ControlLost,
        RoomChanged,
        Stuck,
        Disabled,
        CameraHeld,
        /// <summary>At talk range the game's own check would pick another worker (or none): no Confirm was sent.</summary>
        TalkRefused,
    }

    /// <summary>Snapshot of inputs checked each frame to decide whether an active walk must cancel.</summary>
    public struct WalkCancelState
    {
        public bool Enabled;
        public bool PlayerControl;
        public bool MenuOpen;
        public bool RoomChanged;
        public bool CameraFree;
        public bool RealKeyPressed;
        public bool RealStickMoved;
        public bool RealPadButtonPressed;
        public bool StuckTimedOut;
    }

    /// <summary>
    /// Pure arithmetic for click-to-move (lane B70): analog stick steering in the active camera's frame
    /// (so <see cref="GameInput.Turn"/> rotates it cleanly into the game camera's frame for Game, Third,
    /// and First person), cancel rules, and exact Atel talk-range / facing / priority evaluation.
    /// </summary>
    public static class ClickToMoveMath
    {
        /// <summary>Horizontal arrival radius (field/Unity units) for a plain floor destination.</summary>
        public const float ArriveRadius = 3.5f;
        /// <summary>Horizontal radius for advancing past an intermediate funnel corner.</summary>
        public const float CornerRadius = 4.5f;
        /// <summary>Minimum analog stick magnitude kept above the game's 0.2 deadzone while braking near arrival.</summary>
        public const float MinStickMagnitude = 0.55f;
        /// <summary>Seconds without horizontal movement before a walk stops as stuck (a leader against a wall, or held off
        /// by a standing character). Moving without getting closer to the waypoint ends a walk by
        /// <see cref="CirclingSeconds"/> (<see cref="WalkProgress"/>).</summary>
        public const double StuckSeconds = 1.1;
        /// <summary>Horizontal distance (units) that counts as progress: moved from where the leader last made it
        /// (<see cref="StuckSeconds"/>), or come closer to the walk's current waypoint (<see cref="CirclingSeconds"/>).</summary>
        public const float ProgressDistance = 1.5f;
        /// <summary>Seconds a walk may go on while the leader moves without coming <see cref="ProgressDistance"/> closer to
        /// its current waypoint before the walk stops as stuck (lane B244). Before, any movement was progress: by a corner the
        /// game kept the leader from, the walker steered round and round for as long as the walk lasted (the Great Hall, 15 s
        /// and 2 units net). Three times <see cref="StuckSeconds"/>: turning round at the start of a walk, or stepping aside
        /// round a character, closes on the waypoint all the same and is not circling.</summary>
        public const double CirclingSeconds = StuckSeconds * 3;

        /// <summary>How much closer to its waypoint than it has ever been a leader must come to be still on its way there
        /// (<see cref="WalkProgress.Settled"/>, the review of lane B244): a small step, where <see cref="ProgressDistance"/>
        /// is the stuck rule's own.</summary>
        public const float CloserDistance = 0.1f;
        /// <summary>How far beside a standing actor (<see cref="DeflectAroundObstacle"/>) a walk starts to step aside
        /// around him, and the circle a corner can be kept from the leader by (<see cref="CornerKeptAway"/>, lane B244): the
        /// game keeps the leader out of a circle about a standing character (8.5 units about Auron in the Great Hall), so a
        /// path corner inside it is reached no closer than this circle allows. The camera self-test's talk-all (lane B240)
        /// leaves a path for later while one of its corners stands within this distance of a standing character that is not
        /// its target.</summary>
        public const float AvoidRadius = 9.5f;

        /// <summary>
        /// A walk's progress toward its current waypoint, for the stuck rule (lane B244). Progress is coming
        /// <see cref="ClickToMoveMath.ProgressDistance"/> closer to the waypoint: a leader that only moves, round and round a
        /// standing character the game keeps it off, makes none. Two limits. A leader that stops moving altogether is stuck
        /// after <see cref="ClickToMoveMath.StuckSeconds"/> (the rule of before: a click a wall is in the way of). A leader
        /// that goes on moving without closing is stuck after <see cref="ClickToMoveMath.CirclingSeconds"/>: long enough to
        /// turn round at a walk's start and to step aside round a character, which closes on its waypoint all along. Before
        /// this, any <see cref="ClickToMoveMath.ProgressDistance"/> of movement was progress, and a walk could circle for good.
        /// A leader that has for <see cref="ClickToMoveMath.StuckSeconds"/> not moved, or not come
        /// <see cref="ClickToMoveMath.CloserDistance"/> closer to, the waypoint is settled there (<see cref="Settled"/>):
        /// a corner a character keeps it from is passed as kept away then (<see cref="CornerKeptAway"/>).
        /// Positions and distances are horizontal (x, z).
        /// </summary>
        public struct WalkProgress
        {
            private Vector2 _anchor;
            private double _movedAt;
            private float _closest, _mark;
            private double _closedAt;
            private float _best;
            private double _closerAt;

            /// <summary>A walk beginning with the leader at <paramref name="leader"/>, <paramref name="distance"/> from its
            /// first waypoint, at <paramref name="now"/> (seconds, one clock for the whole walk).</summary>
            public static WalkProgress Begin(Vector2 leader, float distance, double now)
            {
                var progress = new WalkProgress();
                progress._anchor = leader;
                progress._movedAt = now;
                progress.Waypoint(distance, now);
                return progress;
            }

            /// <summary>The walk's target is another waypoint (a corner was passed): its closing starts at
            /// <paramref name="distance"/>, at <paramref name="now"/>. Where the leader last moved stays.</summary>
            public void Waypoint(float distance, double now)
            {
                _closest = _mark = distance;
                _closedAt = now;
                _best = distance;
                _closerAt = now;
            }

            /// <summary>
            /// The leader at <paramref name="leader"/>, <paramref name="distance"/> from the current waypoint, at
            /// <paramref name="now"/>: true when the walk is stuck. Called once a frame while the walk goes on.
            /// </summary>
            public bool Stuck(Vector2 leader, float distance, double now)
            {
                float dx = leader.x - _anchor.x, dz = leader.y - _anchor.y;
                if (dx * dx + dz * dz >= ClickToMoveMath.ProgressDistance * ClickToMoveMath.ProgressDistance)
                {
                    _anchor = leader;
                    _movedAt = now;
                }
                if (distance < _closest) _closest = distance;
                if (_closest <= _mark - ClickToMoveMath.ProgressDistance)
                {
                    _mark = _closest;
                    _closedAt = now;
                }
                if (distance < _best - ClickToMoveMath.CloserDistance)
                {
                    _best = distance;
                    _closerAt = now;
                }
                return now - _movedAt >= ClickToMoveMath.StuckSeconds || now - _closedAt >= ClickToMoveMath.CirclingSeconds;
            }

            /// <summary>
            /// Whether the leader has for <see cref="ClickToMoveMath.StuckSeconds"/> not moved
            /// <see cref="ClickToMoveMath.ProgressDistance"/>, or not come <see cref="ClickToMoveMath.CloserDistance"/>
            /// closer to the current waypoint than it has ever been: it is not on its way to it. A corner a character keeps
            /// the leader from is passed then (<see cref="CornerKeptAway"/>); while the leader moves and comes closer, the
            /// corner may still be reached. Measured against the closest it has ever been, a leader that went away and is
            /// on its way back is settled until it is closer than that: such a corner is held only once the leader is as
            /// close to it as the circle allows. The last time the leader came closer is read as <see cref="Stuck"/> is called.
            /// </summary>
            public bool Settled(double now) => now - Math.Min(_movedAt, _closerAt) >= ClickToMoveMath.StuckSeconds;
        }

        /// <summary>
        /// Evaluates cancel conditions in priority order; returns <see cref="WalkCancelReason.None"/> when the walk may continue.
        /// </summary>
        public static WalkCancelReason CheckCancel(in WalkCancelState s)
        {
            if (!s.Enabled) return WalkCancelReason.Disabled;
            if (s.RoomChanged) return WalkCancelReason.RoomChanged;
            if (s.CameraFree) return WalkCancelReason.CameraHeld;
            if (s.MenuOpen) return WalkCancelReason.MenuOpened;
            if (!s.PlayerControl) return WalkCancelReason.ControlLost;
            if (s.RealKeyPressed) return WalkCancelReason.KeyInput;
            if (s.RealStickMoved) return WalkCancelReason.StickInput;
            if (s.RealPadButtonPressed) return WalkCancelReason.PadButton;
            if (s.StuckTimedOut) return WalkCancelReason.Stuck;
            return WalkCancelReason.None;
        }

        /// <summary>
        /// Whether a mouse click (not touch) is allowed to start a walk under the current camera mode and lock state.
        /// Free camera always holds the mouse; Third and First person hold it while locked for looking.
        /// </summary>
        public static bool PointerAllowedForCamera(CameraMode drawn, bool cursorLocked, bool isTouch)
        {
            if (drawn == CameraMode.Free) return false;
            if (!isTouch && cursorLocked) return false;
            return true;
        }

        /// <summary>
        /// Computes the analog left-stick vector (x right, y forward, each in [-1, 1]) in the active view's frame
        /// (<paramref name="viewForward"/>, <paramref name="viewRight"/>) to walk from <paramref name="playerPos"/>
        /// toward <paramref name="waypoint"/>. <see cref="GameInput"/> applies <see cref="GameInput.Turn"/> afterwards,
        /// so the same direction works in Game, Third person, and First person.
        /// </summary>
        public static Vector2 StickForWaypoint(
            Vector3 playerPos,
            Vector3 waypoint,
            Vector2 viewForward,
            Vector2 viewRight,
            bool isFinalWaypoint,
            float arriveRadius = ArriveRadius,
            float slowRadius = 12f)
        {
            float dx = waypoint.x - playerPos.x;
            float dz = waypoint.z - playerPos.z;
            float distSq = dx * dx + dz * dz;
            float stop = isFinalWaypoint ? arriveRadius : CornerRadius;
            if (distSq <= stop * stop) return Vector2.zero;
            float dist = Mathf.Sqrt(distSq);
            return StickForDirection(new Vector2(dx / dist, dz / dist), dist, viewForward, viewRight, isFinalWaypoint, arriveRadius, slowRadius);
        }

        /// <summary>
        /// Projects a unit horizontal world direction (<paramref name="dir"/>) at remaining distance
        /// <paramref name="dist"/> into the active view's analog left-stick frame.
        /// </summary>
        public static Vector2 StickForDirection(
            Vector2 dir,
            float dist,
            Vector2 viewForward,
            Vector2 viewRight,
            bool isFinalWaypoint,
            float arriveRadius = ArriveRadius,
            float slowRadius = 12f)
        {
            float stop = isFinalWaypoint ? arriveRadius : CornerRadius;
            if (dist <= stop) return Vector2.zero;
            if (dir.sqrMagnitude < 1e-6f || viewForward.sqrMagnitude < 1e-6f || viewRight.sqrMagnitude < 1e-6f) return Vector2.zero;

            float sx = Vector2.Dot(dir, viewRight);
            float sy = Vector2.Dot(dir, viewForward);
            Vector2 stick = new Vector2(sx, sy);
            float len = stick.magnitude;
            if (len < 1e-5f) return Vector2.zero;
            stick /= len;

            float mag = 1f;
            if (isFinalWaypoint && slowRadius > stop && dist < slowRadius)
            {
                float t = Mathf.Clamp01((dist - stop) / (slowRadius - stop));
                mag = Mathf.Lerp(MinStickMagnitude, 1f, t);
            }
            return stick * mag;
        }

        /// <summary>
        /// Smoothly deflects a unit horizontal walk direction (<paramref name="dir"/>) tangentially around a
        /// standing actor at horizontal offset <paramref name="toObstacle"/> so the player steps around NPCs
        /// standing on the open walk mesh instead of stalling against their collision cylinder.
        /// </summary>
        public static Vector2 DeflectAroundObstacle(Vector2 dir, float distToGoal, Vector2 toObstacle, float avoidRadius = AvoidRadius)
        {
            if (dir.sqrMagnitude < 1e-6f || avoidRadius <= 0f) return dir;
            float proj = Vector2.Dot(toObstacle, dir);
            float lookAhead = Mathf.Min(distToGoal, avoidRadius * 2.2f);
            if (proj <= -1f || proj >= lookAhead) return dir;

            Vector2 right = new Vector2(dir.y, -dir.x);
            float lat = Vector2.Dot(toObstacle, right);
            float absLat = Mathf.Abs(lat);
            if (absLat >= avoidRadius) return dir;

            float side = lat >= 0f ? -1f : 1f;
            float proximity = 1f - Mathf.Clamp01(absLat / avoidRadius);
            float longitudinal = 1f - Mathf.Clamp01(Mathf.Max(0f, proj) / (avoidRadius * 2.2f));
            float weight = Mathf.Clamp01(proximity * (0.55f + 0.65f * longitudinal));
            Vector2 steered = dir + right * (side * weight * 1.45f);
            float len = steered.magnitude;
            return len > 1e-5f ? steered / len : dir;
        }

        /// <summary>
        /// Lane B244: whether the standing character at <paramref name="standing"/> keeps the leader (<paramref name="leader"/>)
        /// from reaching the path's corner <paramref name="corner"/>, as far as the leader has come. The game keeps the
        /// leader out of a circle about a standing character (8.5 units about Auron in the Great Hall) and
        /// <see cref="DeflectAroundObstacle"/> steps the walk aside from <paramref name="avoidRadius"/>. A corner inside that
        /// circle is reached no closer than the circle allows: <paramref name="avoidRadius"/> less the corner's distance to
        /// the character, which can be more than <see cref="CornerRadius"/> (the hall: 4.7 against 4.5). So the corner counts
        /// as passed once the leader is that close to it and has settled (<see cref="WalkProgress.Settled"/>), and the
        /// walk goes on; steered at it, the walker circled instead.
        /// Only once the leader has settled (the review of lane B244): the game's circle is each character's own and may be
        /// narrower than the avoid radius, which leaves such a corner reachable while the leader comes closer to it. Passed
        /// at once, the walk cut the corner and some walks ended stuck against a wall that the rule of before brought home.
        /// A corner the leader reaches in the ordinary way is never kept away: one with no character within
        /// <paramref name="avoidRadius"/> less <see cref="CornerRadius"/> of it. Positions are horizontal (x, z).
        /// </summary>
        public static bool CornerKeptAway(Vector2 leader, Vector2 corner, Vector2 standing, float avoidRadius = AvoidRadius)
        {
            float sx = standing.x - corner.x, sz = standing.y - corner.y;
            float allowed = avoidRadius - Mathf.Sqrt(sx * sx + sz * sz);
            if (allowed <= CornerRadius) return false;
            float lx = leader.x - corner.x, lz = leader.y - corner.y;
            return lx * lx + lz * lz <= allowed * allowed;
        }

        /// <summary>
        /// The game's facing angle in radians (<c>atan2(dz, dx)</c>, matching <c>Math_YawPitchTo</c> and
        /// <see cref="CameraMath.HeadingDirection"/>) from <paramref name="from"/> to <paramref name="to"/>.
        /// </summary>
        public static float GameHeadingTo(Vector3 from, Vector3 to) =>
            Mathf.Atan2(to.z - from.z, to.x - from.x);

        /// <summary>
        /// Exact replica of <c>Math_FacingWithin</c> (<c>0x0088b780</c>): whether the direction from
        /// <paramref name="fromXZ"/> to <paramref name="toXZ"/> lies strictly within <paramref name="tolRad"/>
        /// of <paramref name="headingRad"/>.
        /// </summary>
        public static bool FacingWithin(float headingRad, float tolRad, Vector2 fromXZ, Vector2 toXZ)
        {
            if (float.IsNaN(headingRad) || float.IsNaN(tolRad) || tolRad <= 0f) return false;
            float dx = toXZ.x - fromXZ.x;
            float dz = toXZ.y - fromXZ.y;
            float targetAngle;
            if (Mathf.Abs(dx) == 0f) targetAngle = dz >= 0f ? Mathf.PI * 0.5f : -Mathf.PI * 0.5f;
            else if (Mathf.Abs(dz) == 0f) targetAngle = dx >= 0f ? 0f : Mathf.PI;
            else targetAngle = Mathf.Atan2(dz, dx);
            float diff = Mathf.Abs(CameraMath.WrapRadians(targetAngle - headingRad));
            return diff < tolRad;
        }

        /// <summary>
        /// Evaluates the game's talk range and height-band check (<c>Atel_CheckTouchTalk</c>,
        /// <c>Atel_CheckLineTouch</c>, <c>Atel_CheckBoxTrigger</c>) for <paramref name="target"/> against
        /// <paramref name="playerUnityPos"/> (converted back to field space: y negated).
        /// Outputs the nearest point on the target in Unity space, its competition distance squared
        /// (as stored in <c>ctx + 0x1ec</c>), and whether the player is in talk reach.
        /// </summary>
        public static bool EvaluateTalkReach(
            in TalkTargetInfo target,
            Vector3 playerUnityPos,
            out Vector3 nearestUnityPoint,
            out float competitionDistSq)
        {
            Vector3 playerField = new Vector3(playerUnityPos.x, -playerUnityPos.y, playerUnityPos.z);
            float reach = target.Reach;
            float reachSq = reach * reach;
            competitionDistSq = float.PositiveInfinity;

            switch (target.WorkerType)
            {
                case 1:
                {
                    Vector3 p = new Vector3(target.PosX, target.PosY, target.PosZ);
                    nearestUnityPoint = MapData.World(p.x, p.y, p.z);
                    float dx = playerField.x - p.x;
                    float dy = playerField.y - p.y;
                    float dz = playerField.z - p.z;
                    bool sphere = target.HeightBand < 0f;
                    float lSq = sphere ? dx * dx + dy * dy + dz * dz : dx * dx + dz * dz;
                    competitionDistSq = lSq;
                    if (!(lSq < reachSq)) return false;
                    if (!sphere && !(Mathf.Abs(dy) < target.HeightBand)) return false;
                    return true;
                }
                case 2:
                {
                    Vector3 p = new Vector3(target.PosX, target.PosY, target.PosZ);
                    Vector3 q = new Vector3(target.AuxX, target.AuxY, target.AuxZ);
                    float pqx = q.x - p.x, pqz = q.z - p.z;
                    float lenSq = pqx * pqx + pqz * pqz;
                    float t = lenSq > 1e-6f ? Mathf.Clamp01(((playerField.x - p.x) * pqx + (playerField.z - p.z) * pqz) / lenSq) : 0f;
                    Vector3 n = Vector3.Lerp(p, q, t);
                    nearestUnityPoint = MapData.World(n.x, n.y, n.z);
                    float dx = n.x - playerField.x;
                    float dz = n.z - playerField.z;
                    float lSq = dx * dx + dz * dz;
                    bool inBand = target.HeightBand <= 0f || Mathf.Abs(playerField.y - n.y) <= target.HeightBand;
                    competitionDistSq = reachSq; // Atel_CheckLineTouch writes reach^2 to ctx+0x1ec
                    return lSq <= reachSq && inBand;
                }
                case 3:
                {
                    Vector3 p = new Vector3(target.PosX, target.PosY, target.PosZ);
                    nearestUnityPoint = MapData.World(p.x, p.y, p.z);
                    float hx = target.AuxX;
                    float yaw = target.AuxY;
                    float hz = target.AuxZ;
                    float hy = target.HeightBand;
                    float rx = playerField.x - p.x;
                    float ry = playerField.y - p.y;
                    float rz = playerField.z - p.z;
                    float c = Mathf.Cos(-yaw), s = Mathf.Sin(-yaw);
                    float bx = rx * c - rz * s;
                    float bz = rz * c + rx * s;
                    float cx = Mathf.Clamp(bx, -hx, hx);
                    float cz = Mathf.Clamp(bz, -hz, hz);
                    bool inside = bx > -hx && bx < hx && bz > -hz && bz < hz && (hy <= 0f || Mathf.Abs(ry) < hy);
                    bool inBand = hy <= 0f || Mathf.Abs(ry) <= hy;
                    float dx = bx - cx, dz = bz - cz;
                    float lSq = dx * dx + dz * dz;
                    competitionDistSq = reachSq; // Atel_CheckBoxTrigger writes reach^2 to ctx+0x1ec
                    return inside || (inBand && lSq <= reachSq);
                }
                default:
                    nearestUnityPoint = MapData.World(target.PosX, target.PosY, target.PosZ);
                    return false;
            }
        }

        /// <summary>
        /// Simulates the game's talk-target winner (<c>ctx + 0x1e8</c>) across <paramref name="targets"/>
        /// when the player stands at <paramref name="playerUnityPos"/> facing <paramref name="playerHeadingRad"/>.
        /// Returns the winning worker id, or -1 when no target qualifies.
        /// </summary>
        public static int PredictTalkWinner(
            IReadOnlyList<TalkTargetInfo> targets,
            int count,
            Vector3 playerUnityPos,
            float playerHeadingRad) => PredictTalkWinnerCore(targets, count, playerUnityPos, playerHeadingRad);

        /// <summary>
        /// Whether a click-to-talk presses Confirm: only when the game's own talk check (<paramref name="predictedWinner"/>,
        /// <see cref="PredictTalkWinner"/>) picks the clicked worker. Confirm starts whatever the game picks, so a tap with
        /// another worker (or none) winning would talk to the wrong person or press Confirm into nothing.
        /// </summary>
        public static bool ConfirmTalk(int predictedWinner, int clickedWorker) => predictedWinner >= 0 && predictedWinner == clickedWorker;

        private static int PredictTalkWinnerCore(
            IReadOnlyList<TalkTargetInfo> targets,
            int count,
            Vector3 playerUnityPos,
            float playerHeadingRad)
        {
            int bestWorker = -1;
            float bestDistSq = float.PositiveInfinity;
            Vector2 playerXZ = new Vector2(playerUnityPos.x, playerUnityPos.z);

            for (int i = 0; i < count && i < targets.Count; i++)
            {
                var t = targets[i];
                if (!EvaluateTalkReach(t, playerUnityPos, out Vector3 nearUnity, out float compSq)) continue;
                if (bestWorker >= 0 && !(bestDistSq > compSq)) continue;
                Vector2 targetXZ = new Vector2(nearUnity.x, nearUnity.z);
                if (!FacingWithin(playerHeadingRad, t.AngleTol, playerXZ, targetXZ)) continue;
                bestWorker = t.WorkerId;
                bestDistSq = compSq;
            }
            return bestWorker;
        }

        /// <summary>
        /// Computes an ideal walk destination in Unity space to talk to <paramref name="target"/> from
        /// <paramref name="playerUnityPos"/>: stops comfortably inside <see cref="TalkTargetInfo.Reach"/>
        /// on the player's side of the target, snapped to open floor when <paramref name="nav"/> is provided.
        /// </summary>
        public static Vector3 ApproachPointForTalk(in TalkTargetInfo target, Vector3 playerUnityPos, WalkMeshNav? nav)
        {
            EvaluateTalkReach(target, playerUnityPos, out Vector3 nearUnity, out _);
            Vector3 fromTarget = playerUnityPos - nearUnity;
            fromTarget.y = 0f;
            float dist = fromTarget.magnitude;
            float standDist = Mathf.Clamp(target.Reach * 0.55f, 3.5f, Mathf.Max(3.5f, target.Reach - 3f));
            Vector3 desired = dist > standDist && dist > 1e-3f
                ? nearUnity + (fromTarget / dist) * standDist
                : playerUnityPos;
            desired.y = nearUnity.y;
            if (nav != null && nav.NearestOpenPoint(desired, Mathf.Max(target.Reach, 18f), out Vector3 open, out _))
                return open;
            return desired;
        }

        /// <summary>Most links followed from a prop to its holder (a prop on a prop on a character).</summary>
        public const int MaxHoldDepth = ActorGroup.MaxHoldDepth;

        /// <summary>
        /// Lane B99 / B108: the character a held prop belongs to (shared rule in <see cref="ActorGroup.HolderOf"/>).
        /// </summary>
        public static int HolderOf(IReadOnlyList<FFXU.Api.Actor> actors, int slot) =>
            ActorGroup.HolderOf(actors, slot);

        private static FFXU.Api.Actor? FindActor(IReadOnlyList<FFXU.Api.Actor> actors, int slot)
        {
            for (int i = 0; i < actors.Count; i++)
                if (actors[i].Slot == slot) return actors[i];
            return null;
        }

        /// <summary>Lane B99 / B108: whether the character in <paramref name="slot"/> is a prop someone holds.</summary>
        public static bool IsHeld(IReadOnlyList<FFXU.Api.Actor> actors, int slot) =>
            ActorGroup.IsHeld(actors, slot);

        /// <summary>Lane B99: whether the character in <paramref name="slot"/> is the party leader.</summary>
        public static bool IsPlayerSlot(IReadOnlyList<FFXU.Api.Actor> actors, int slot) =>
            actors != null && slot >= 0 && FindActor(actors, slot) is { Player: true };

        /// <summary>
        /// Lane B99 / B108: collects the slots of every prop held by <paramref name="holderSlot"/> (directly or through
        /// intermediate props) into <paramref name="into"/> without clearing it.
        /// </summary>
        public static void CollectHeldSlots(IReadOnlyList<FFXU.Api.Actor> actors, int holderSlot, List<ushort> into) =>
            ActorGroup.CollectHeldSlots(actors, holderSlot, into);

        /// <summary>
        /// Lane B99: which of <paramref name="targets"/> a click on the character in <paramref name="slot"/> talks to.
        /// A held prop belongs to its holder: the holder's talk target, or -1 when the holder has none or is the party
        /// leader (a prop's own worker is never the target: the game keeps its place where the prop was made, not in the
        /// holder's hand). Returns the index into <paramref name="targets"/>.
        /// </summary>
        public static int TalkIndexForSlot(IReadOnlyList<TalkTargetInfo> targets, int count, IReadOnlyList<FFXU.Api.Actor> actors, int slot)
        {
            int holder = HolderOf(actors, slot);
            if (holder < 0) holder = slot;
            if (IsPlayerSlot(actors, holder)) return -1;
            for (int i = 0; i < count && i < targets.Count; i++)
                if (targets[i].WorkerType == 1 && targets[i].ActorSlot == holder) return i;
            return -1;
        }

        /// <summary>
        /// Lane B99: whether a talk target is a held prop's own worker (its actor is bound to a holder), which a click
        /// never takes as a target: the prop goes with its holder (<see cref="TalkIndexForSlot"/>).
        /// </summary>
        public static bool IsPropTarget(in TalkTargetInfo target, IReadOnlyList<FFXU.Api.Actor> actors) =>
            target.WorkerType == 1 && target.ActorSlot >= 0 && IsHeld(actors, target.ActorSlot);

        /// <summary>
        /// Tests <paramref name="ray"/> against <paramref name="bounds"/> expanded by <paramref name="expand"/> (total
        /// size growth, as <see cref="Bounds.Expand(float)"/>), returning true with positive ray distance on hit.
        /// Testing a holder and each held prop separately avoids an inflated combined AABB around long props.
        /// </summary>
        public static bool IntersectExpandedBounds(Ray ray, Bounds bounds, float expand, out float distance)
        {
            bounds.Expand(expand);
            if (bounds.IntersectRay(ray, out float d) && d > 0f)
            {
                distance = d;
                return true;
            }
            distance = float.PositiveInfinity;
            return false;
        }

        /// <summary>
        /// Ray-sphere intersection helper for picking a talkable target without renderer bounds.
        /// </summary>
        public static bool RaySphere(Ray ray, Vector3 center, float radius, out float distance)
        {
            distance = 0f;
            Vector3 oc = ray.origin - center;
            float b = Vector3.Dot(oc, ray.direction);
            float c = Vector3.Dot(oc, oc) - radius * radius;
            float disc = b * b - c;
            if (disc < 0f) return false;
            float sqrt = Mathf.Sqrt(disc);
            float t = -b - sqrt;
            if (t <= 0f) t = -b + sqrt;
            if (t <= 0f) return false;
            distance = t;
            return true;
        }

        /// <summary>
        /// Ray-segment capsule intersection helper for picking a type-2 LineTrigger talk target.
        /// </summary>
        public static bool RayCapsuleSegment(Ray ray, Vector3 a, Vector3 b, float radius, out float distance)
        {
            distance = 0f;
            Vector3 u = ray.direction;
            Vector3 v = b - a;
            Vector3 w = ray.origin - a;
            float uu = Vector3.Dot(u, u);
            float uv = Vector3.Dot(u, v);
            float vv = Vector3.Dot(v, v);
            float uw = Vector3.Dot(u, w);
            float vw = Vector3.Dot(v, w);
            float denom = uu * vv - uv * uv;
            float sc, tc;
            if (denom < 1e-6f)
            {
                sc = 0f;
                tc = vv > 1e-6f ? Mathf.Clamp01(vw / vv) : 0f;
            }
            else
            {
                sc = (uv * vw - vv * uw) / denom;
                tc = (uu * vw - uv * uw) / denom;
                if (tc < 0f) { tc = 0f; sc = -uw / uu; }
                else if (tc > 1f) { tc = 1f; sc = (uv - uw) / uu; }
                if (sc < 0f) { sc = 0f; tc = vv > 1e-6f ? Mathf.Clamp01(vw / vv) : 0f; }
            }
            Vector3 pRay = ray.origin + u * sc;
            Vector3 pSeg = a + v * tc;
            if ((pRay - pSeg).sqrMagnitude > radius * radius) return false;
            if (sc <= 0f) return false;
            distance = sc;
            return true;
        }
    }
}
