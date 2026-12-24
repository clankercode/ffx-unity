// FFXU (lane B600, mp-figures): plays out the poses another player sent, so a figure moves smoothly at any frame rate
// although its poses come about 15 times a second, late, twice or out of order. Pure C#, no Unity objects, no clock of
// its own: every call is given the host's time. Rules (the multiplayer design's presence playout): a ring of 32 poses;
// drawn 100 ms behind the newest; past the newest pose the figure goes on along its facing at its own speed for at most
// 250 ms, and not at all when it stands; a jump over 60 units is a teleport (it snaps); between two poses a Hermite
// curve whose tangents are at most 1.5 times the chord, with the height linear; the facing is the direction (cos, sin)
// in the game's (X, Z). Three rules of our own: a sender's clock put back by 1 to 5 s is seen after four poses; a
// figure that stood sets off at most 100 ms before the pose it goes to; and when a late pose shows that the figure was
// carried on to a wrong place, the way back is eased over 100 ms (lane mp-figures-polish), not made in one frame; after a
// time in which it was not drawn it is at the true place at once.
#nullable enable
using System;
using UnityEngine;

namespace FFXU.Runtime.Field
{
    /// <summary>One pose as it came from the other player: game (field) coordinates.</summary>
    internal struct RemotePose
    {
        /// <summary>The sender's time, in milliseconds on any steady clock (only differences count).</summary>
        public double T;
        /// <summary>The room (map number) the pose is in.</summary>
        public int Room;
        public float X, Y, Z;
        /// <summary>Radians: the figure faces (cos, sin) in (X, Z).</summary>
        public float Facing;
        /// <summary>Ground speed in units a second.</summary>
        public float Speed;
        /// <summary>The game's movement value: 0 stands, up to 18 walks, more runs; -1 not known (the speed decides).</summary>
        public float Gait;
    }

    /// <summary>Where and how a figure is drawn at one moment (<see cref="RemoteFigurePlayout.Sample"/>).</summary>
    internal struct RemoteFigureState
    {
        public Vector3 Position;
        public float Facing;
        /// <summary>The ground speed between the two poses, units a second.</summary>
        public float Speed;
        /// <summary>The movement value of the pose that decides now, never one between two poses; worked out from that pose's
        /// speed where the sender did not know it.</summary>
        public float Gait;
        /// <summary>The figure jumped since the last sample (a teleport or its first pose): nothing is blended across it.</summary>
        public bool Snapped;
        /// <summary>Drawn past the newest pose.</summary>
        public bool Extrapolated;
    }

    /// <summary>One figure's pose playout (see the file's head). No allocation after construction.</summary>
    internal sealed class RemoteFigurePlayout
    {
        public const int Capacity = 32;
        public const double DelayMs = 100, MaxExtrapolationMs = 250;
        /// <summary>How long the way from a guessed place to the true one takes, once a late pose told it.</summary>
        public const double CorrectionMs = 100;
        public const float TeleportDistance = 60f, TangentCap = 1.5f;
        public const float MaxPosition = 1e5f, MaxFacing = 4f * Mathf.PI, MaxSpeed = 2000f, MaxGait = 200f;
        /// <summary>The game's own run threshold for the party (<c>+0x170</c>): a gait above it runs.</summary>
        public const float RunGait = 18f;
        /// <summary>A gait's ground speed in units a second (the game moves <c>gait * 0.05</c> units an update of 1/30 s).</summary>
        public const float SpeedPerGait = 1.5f;
        /// <summary>A sender's time this far behind the newest is a clock that started over, not a late pose.</summary>
        public const double RestartMs = 5000;
        /// <summary>A smaller step back is a clock put back too, not late packets, when <see cref="BehindPoses"/> poses in a
        /// row, each later than the one before it, are further than <see cref="BehindMs"/> behind the newest.</summary>
        public const double BehindMs = 1000;
        public const int BehindPoses = 4;
        /// <summary>The drawn time is moved at most this share faster or slower to follow the arrivals.</summary>
        private const double MaxSlew = 0.1;
        /// <summary>A drawn time this far off is set, not slewed (a gap, a paused game); a figure not sampled for longer was not
        /// drawn, and its last place counts for nothing.</summary>
        private const double SnapClockMs = 400;

        private readonly RemotePose[] _ring = new RemotePose[Capacity];
        /// <summary>For each pose, the host's time it came less the sender's: the smallest is the least delayed.</summary>
        private readonly double[] _offset = new double[Capacity];
        /// <summary>For each pose, the moment drawn when it came: a figure standing until then had not begun to move to it.</summary>
        private readonly double[] _met = new double[Capacity];
        private int _count;
        private bool _started;
        private double _drawn, _sampledAt;
        /// <summary>Poses in a row far behind the newest, and the time of the last of them.</summary>
        private int _behind;
        private double _behindT;
        /// <summary>The start of the segment last drawn, to see a teleport passed between two samples.</summary>
        private double _snappedUpTo = double.NegativeInfinity;
        /// <summary>The last sample was drawn past the newest pose, and that pose.</summary>
        private bool _ahead;
        private RemotePose _aheadOf;
        /// <summary>From the true place and facing to the drawn one when a late pose came, and the host's time then.</summary>
        private Vector3 _off;
        private float _offTurn;
        private double _offAt = double.NegativeInfinity;

        /// <summary>Poses held.</summary>
        public int Count => _count;

        /// <summary>The newest pose held (only while <see cref="Count"/> &gt; 0).</summary>
        public RemotePose Newest => _ring[_count - 1];

        /// <summary>
        /// Whether a pose can be drawn: |position| at most 1e5, |facing| at most 4 pi, speed 0 to 2000, gait -1 or 0 to
        /// 200, every number finite. <paramref name="why"/> names the first that is not.
        /// </summary>
        public static bool Valid(in RemotePose p, out string why)
        {
            why = "";
            if (double.IsNaN(p.T) || double.IsInfinity(p.T) || Math.Abs(p.T) > 1e15) why = "t must be a time in milliseconds";
            else if (p.Room < 0 || p.Room > 0xffff) why = "room must be 0 to 65535";
            else if (!(Math.Abs(p.X) <= MaxPosition && Math.Abs(p.Y) <= MaxPosition && Math.Abs(p.Z) <= MaxPosition))
                why = "x, y and z must be within 100000";
            else if (!(Math.Abs(p.Facing) <= MaxFacing)) why = "facing must be within 4 pi";
            else if (!(p.Speed >= 0f && p.Speed <= MaxSpeed)) why = "speed must be 0 to 2000";
            else if (!(p.Gait == -1f || p.Gait >= 0f && p.Gait <= MaxGait)) why = "gait must be -1 or 0 to 200";
            return why.Length == 0;
        }

        /// <summary>Forgets every pose.</summary>
        public void Clear()
        {
            _count = 0;
            _started = false;
            _behind = 0;
            _snappedUpTo = double.NegativeInfinity;
            _ahead = false;
            _offAt = double.NegativeInfinity;
        }

        /// <summary>
        /// Takes one pose that came at <paramref name="nowMs"/>. False when it is not valid (<paramref name="why"/>). A
        /// repeated pose and one older than the ring reaches change nothing and are no fault; a late one takes its place
        /// in time; of two with the same time the one that came last counts (a stop within the millisecond of a step). A pose of another room,
        /// or of a clock that was put back, starts the ring again.
        /// </summary>
        public bool Push(in RemotePose p, double nowMs, out string why)
        {
            if (!Valid(p, out why)) return false;
            if (_count > 0)
            {
                var newest = _ring[_count - 1];
                if (p.T >= newest.T - BehindMs) _behind = 0;
                else if (_behind == 0 || p.T > _behindT) { _behind++; _behindT = p.T; }
                if (p.T < newest.T - RestartMs || _behind >= BehindPoses) Clear();
                else if (p.Room != newest.Room)
                {
                    if (p.T < newest.T) return true; // a late pose of the room the player left
                    Clear();
                }
            }
            double met = _started ? _drawn : double.NegativeInfinity;
            int at = _count;
            while (at > 0 && _ring[at - 1].T > p.T) at--;
            if (at > 0 && _ring[at - 1].T == p.T)
            {
                _ring[at - 1] = p;
                _offset[at - 1] = Math.Min(_offset[at - 1], nowMs - p.T);
                return true;
            }
            if (_count == Capacity)
            {
                if (at == 0) return true;
                Array.Copy(_ring, 1, _ring, 0, at - 1);
                Array.Copy(_offset, 1, _offset, 0, at - 1);
                Array.Copy(_met, 1, _met, 0, at - 1);
                at--;
            }
            else
            {
                Array.Copy(_ring, at, _ring, at + 1, _count - at);
                Array.Copy(_offset, at, _offset, at + 1, _count - at);
                Array.Copy(_met, at, _met, at + 1, _count - at);
                _count++;
            }
            _ring[at] = p;
            _offset[at] = nowMs - p.T;
            _met[at] = met;
            return true;
        }

        /// <summary>
        /// When the way from pose <paramref name="i"/> to the next begins. A standing player sends about one pose a second:
        /// its next pose is not the end of a second's walk, so the figure stands until the delay before that pose, or
        /// until the pose came if that was later. Else the turn and the first step would be over in one frame.
        /// </summary>
        private double Leaves(int i) =>
            Moves(_ring[i]) ? _ring[i].T : Math.Max(_ring[i].T, Math.Max(_ring[i + 1].T - DelayMs, _met[i + 1]));

        /// <summary>The pose's movement value: its own, or the one its ground speed stands for when the sender did not know it.</summary>
        private static float GaitOf(in RemotePose p) => p.Gait >= 0f ? p.Gait : p.Speed / SpeedPerGait;

        /// <summary>Whether a pose walks: a known gait decides, else its speed.</summary>
        public static bool Moves(in RemotePose p) => p.Gait >= 0f ? p.Gait > 0f : p.Speed > 0f;

        /// <summary>
        /// The figure at the host's time <paramref name="nowMs"/>; false while no pose came. Time only goes forward: the
        /// drawn moment follows 100 ms behind the arrivals, eased when their delay changes, so a late packet never makes
        /// the figure step back.
        /// </summary>
        public bool Sample(double nowMs, out RemoteFigureState s)
        {
            s = default;
            if (_count == 0) return false;
            double offset = double.PositiveInfinity;
            for (int i = 0; i < _count; i++) if (_offset[i] < offset) offset = _offset[i];
            double want = nowMs - offset - DelayMs;
            bool first = !_started;
            if (first) _drawn = want;
            else
            {
                double dt = Math.Max(0, nowMs - _sampledAt);
                double off = want - (_drawn + dt);
                double slew = Math.Abs(off) > SnapClockMs ? off : Math.Max(-dt * MaxSlew, Math.Min(dt * MaxSlew, off));
                _drawn = Math.Max(_drawn, _drawn + dt + slew);
            }
            // not drawn for a while (a menu, a battle, hidden by its mod): nobody saw the guess, so there is no way back from it
            if (!first && nowMs - _sampledAt > SnapClockMs) { _ahead = false; _offAt = double.NegativeInfinity; }
            _started = true;
            _sampledAt = nowMs;
            s.Snapped = first;
            Place(ref s);
            Correct(nowMs, ref s);
            return true;
        }

        /// <summary>Where the poses held put the figure at the drawn moment.</summary>
        private void Place(ref RemoteFigureState s)
        {
            // the pose at or before the drawn moment
            int k = _count - 1;
            while (k > 0 && _ring[k].T > _drawn) k--;
            var a = _ring[k];
            // a teleport passed since the last sample (between any two poses up to this one)
            for (int i = k; i > 0 && _ring[i].T > _snappedUpTo; i--)
                if (Teleports(_ring[i - 1], _ring[i])) { s.Snapped = true; break; }
            _snappedUpTo = Math.Max(_snappedUpTo, a.T);

            s.Facing = a.Facing;
            s.Speed = a.Speed;
            s.Gait = GaitOf(a);
            s.Position = new Vector3(a.X, a.Y, a.Z);
            if (_drawn <= a.T) return; // before the first pose: it waits there

            if (k == _count - 1)
            {
                if (!Moves(a)) return;
                s.Extrapolated = true;
                s.Position = CarriedOn(a);
                // the time is over and no news came: it stands, not walks on the spot
                if (_drawn - a.T > MaxExtrapolationMs) { s.Speed = 0f; s.Gait = 0f; }
                return;
            }

            var b = _ring[k + 1];
            if (Teleports(a, b)) return; // it stays at the old place until the new pose's time
            double from = Leaves(k), span = b.T - from;
            if (_drawn <= from) return; // it stands yet
            float u = (float)((_drawn - from) / span);
            float dx = b.X - a.X, dz = b.Z - a.Z;
            float chord = Mathf.Sqrt(dx * dx + dz * dz);
            Velocity(k, out float ax, out float az);
            Velocity(k + 1, out float bx, out float bz);
            Tangent(ref ax, ref az, span, chord);
            Tangent(ref bx, ref bz, span, chord);
            float u2 = u * u, u3 = u2 * u;
            float h00 = 2f * u3 - 3f * u2 + 1f, h10 = u3 - 2f * u2 + u, h01 = 3f * u2 - 2f * u3, h11 = u3 - u2;
            s.Position = new Vector3(h00 * a.X + h10 * ax + h01 * b.X + h11 * bx, a.Y + (b.Y - a.Y) * u,
                h00 * a.Z + h10 * az + h01 * b.Z + h11 * bz);
            s.Facing = a.Facing + Turn(a.Facing, b.Facing) * u;
            s.Speed = a.Speed + (b.Speed - a.Speed) * u;
            // which move is played changes at the pose that says so, never at a number between two gaits
            s.Gait = GaitOf(u < 0.5f ? a : b);
        }

        /// <summary>
        /// Where a moving figure is at the drawn moment when <paramref name="a"/> is the last that is known of it: on along
        /// its facing at its own speed, for <see cref="MaxExtrapolationMs"/> at most. Never the way between the last two
        /// poses over their time: packets that came in a bunch are stamped a millisecond or less apart, and that quotient
        /// has no limit.
        /// </summary>
        private Vector3 CarriedOn(in RemotePose a)
        {
            float way = (float)(a.Speed * Math.Min(_drawn - a.T, MaxExtrapolationMs) / 1000.0);
            float x = a.X + Mathf.Cos(a.Facing) * way, z = a.Z + Mathf.Sin(a.Facing) * way;
            return Mathf.Abs(x) <= MaxPosition && Mathf.Abs(z) <= MaxPosition ? new Vector3(x, a.Y, z) : new Vector3(a.X, a.Y, a.Z);
        }

        /// <summary>
        /// A figure carried on past its newest pose is at a guessed place. When a later pose tells the true one, the
        /// difference is kept and let go over <see cref="CorrectionMs"/>; one as long as a teleport is not walked back.
        /// </summary>
        private void Correct(double nowMs, ref RemoteFigureState s)
        {
            var newest = _ring[_count - 1];
            if (s.Snapped) _offAt = double.NegativeInfinity;
            else if (_ahead && !Same(newest, _aheadOf))
            {
                // against where the guess would be now, not where it was a frame ago: a guess that was right costs no step
                float rest = Left(nowMs);
                _off = CarriedOn(_aheadOf) + _off * rest - s.Position;
                _offTurn = Turn(s.Facing, _aheadOf.Facing + _offTurn * rest);
                _offAt = nowMs;
                if (_off.sqrMagnitude >= TeleportDistance * TeleportDistance) { _offAt = double.NegativeInfinity; s.Snapped = true; }
            }
            _ahead = s.Extrapolated;
            _aheadOf = newest;
            float left = Left(nowMs);
            if (left <= 0f) return;
            s.Position += _off * left;
            s.Facing += _offTurn * left;
        }

        /// <summary>The share of the correction still to go: 1 when it begins, 0 when its time is over, without a jerk at either end.</summary>
        private float Left(double nowMs)
        {
            double t = (nowMs - _offAt) / CorrectionMs;
            if (!(t < 1.0)) return 0f;
            float u = (float)Math.Max(0.0, t);
            return (1f - u) * (1f - u) * (1f + 2f * u);
        }

        /// <summary>Whether two poses carry a figure on in the same way.</summary>
        private static bool Same(in RemotePose a, in RemotePose b) =>
            a.T == b.T && a.X == b.X && a.Y == b.Y && a.Z == b.Z && a.Facing == b.Facing && a.Speed == b.Speed && a.Gait == b.Gait;

        private static bool Teleports(in RemotePose a, in RemotePose b)
        {
            float x = b.X - a.X, y = b.Y - a.Y, z = b.Z - a.Z;
            return x * x + y * y + z * z > TeleportDistance * TeleportDistance;
        }

        /// <summary>
        /// The ground velocity at pose <paramref name="i"/> for a segment's tangent (which is capped), in units a millisecond: across its neighbours where it has
        /// both, else from its one neighbour, else its own speed along its facing. A teleport is no neighbour; a standing
        /// pose has none.
        /// </summary>
        private void Velocity(int i, out float vx, out float vz)
        {
            var p = _ring[i];
            vx = vz = 0f;
            if (!Moves(p)) return;
            int lo = i > 0 && !Teleports(_ring[i - 1], p) ? i - 1 : i;
            int hi = i < _count - 1 && !Teleports(p, _ring[i + 1]) ? i + 1 : i;
            double span = _ring[hi].T - (lo < i ? Leaves(lo) : p.T);
            if (hi == lo || !(span > 0))
            {
                vx = Mathf.Cos(p.Facing) * p.Speed / 1000f;
                vz = Mathf.Sin(p.Facing) * p.Speed / 1000f;
                return;
            }
            vx = (float)((_ring[hi].X - _ring[lo].X) / span);
            vz = (float)((_ring[hi].Z - _ring[lo].Z) / span);
        }

        /// <summary>A velocity as the segment's tangent, at most <see cref="TangentCap"/> times its chord.</summary>
        private static void Tangent(ref float x, ref float z, double span, float chord)
        {
            x = (float)(x * span);
            z = (float)(z * span);
            float len = Mathf.Sqrt(x * x + z * z), cap = TangentCap * chord;
            if (len <= cap) return;
            float k = cap / len;
            x *= k;
            z *= k;
        }

        /// <summary>The short way from one facing to another, in radians.</summary>
        internal static float Turn(float from, float to)
        {
            float d = (to - from) % (2f * Mathf.PI);
            if (d > Mathf.PI) d -= 2f * Mathf.PI;
            else if (d < -Mathf.PI) d += 2f * Mathf.PI;
            return d;
        }
    }
}
