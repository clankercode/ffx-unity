// FFXU (lane B616, wedding-train-slope-friction): draped cloth on sloped floors.
#nullable enable
using UnityEngine;

namespace FFXU.Runtime.Animation
{
    internal sealed partial class ClothChainDriver
    {
        // Lane B616 (owner, build 301 omeg00: "it clips and acts weirdly on sloped terrain ... it should have like higher
        // friction against the ground almost so it trails correctly. when facing looking downhill ... the train will like
        // slide down in front of her"). Three faults, all of a floor that is not level:
        // - a link the floor carries was still pulled straight down, and the only way down along a slope is downhill: at 10
        //   degrees the whole train lay in front of her from the first frame (HoldOnSlope);
        // - the floor under a link's tip was never above the joint it hangs from (a ledge is not a floor to climb), so
        //   where the floor rises behind her there was none, and the tip sank up to 6 units through it (Climbs);
        // - a slope further up read as a plate over the tip's floor and floated the train over it (FootprintAbove).
        // None of it runs where every floor near is level: there the cloth moves as it did.

        /// <summary>Lane B616: the slope rules (off with <c>--no-cloth-slope</c>, for the before picture and the tests that
        /// show the fault).</summary>
        internal static bool SlopeFloor = !GameSettings.Flag("no-cloth-slope");

        /// <summary>Lane B616: Coulomb friction of cloth on the floor. The floor holds a lying link against a slope up to
        /// the angle whose tangent this is (45 degrees); on a steeper one only the rest of the pull slides it.</summary>
        internal static float FloorFriction = 1f;

        /// <summary>Lane B616: the steepest floor a train follows up behind her (rise over run).</summary>
        internal const float MaxClimb = 1.2f;

        /// <summary>Lane B616: how many times harder a link lying in front of her leans back (1 once it lies within about 25
        /// degrees of its own lean).</summary>
        private const float LeanRound = 4f;

        /// <summary>Lane B616: a floor whose normal is nearer straight up than this is level.</summary>
        private const float LevelNormal = 0.99995f;

        /// <summary>Lane B616: how quickly (seconds, a time constant) a link takes the slope of the floor it has come to
        /// lie on: a room's floor is flat triangles, and a joint resting on an edge must not turn with every one.</summary>
        private const float LieSeconds = 0.08f;

        /// <summary>Lane B616: how long (seconds, a time constant) a drawing lift takes to let go by a slope.</summary>
        private const float LiftLetGoSeconds = 0.25f;

        /// <summary>Lane B616: some joint's drawing lift is still letting go.</summary>
        private bool _liftHeld;

        /// <summary>Lane B616: each joint's lift this tick (<see cref="LiftForDraw"/>), no lower than last tick's as far as
        /// that has let go. No allocation.</summary>
        private void HoldLifts(float dt, bool cut)
        {
            float keep = cut || !_liftHeld ? 0f : Mathf.Exp(-dt / LiftLetGoSeconds);
            _liftHeld = false;
            for (int c = 0; c < _chains.Length; c++)
            {
                var st = _chains[c];
                for (int j = 0; j < st.Lift.Length; j++)
                {
                    float now = Mathf.Max(st.Lift[j], 0f), held = st.LiftHeld[j] * keep;
                    // under a hundredth of the clearance a lift is gone
                    st.LiftHeld[j] = held > now && held > 0.01f * FloorClearance ? held : now;
                    if (st.LiftHeld[j] <= 0f) continue;
                    st.Lift[j] = st.LiftHeld[j];
                    _liftHeld = true;
                }
            }
        }

        /// <summary>Lane B616: whether a floor near the character is not level (read with each gather).</summary>
        private bool _slopedNear;

        /// <summary>The highest floor under <paramref name="p"/> no higher than <paramref name="ceiling"/>, the floors up a
        /// slope among them; false with none.</summary>
        private bool TryFloor(Vector3 p, float ceiling, out Plane floor, out float y)
        {
            floor = default;
            y = float.NegativeInfinity;
            if (_nearCount > 0 && _nearGrid.TryPlaneUnder(p, ceiling, -1, out floor, out _, high: true)) y = HeightAt(floor, p);
            if (_drawnNear || _slopedNear) Rooms3D.WalkFloor.TryDrawnAbove(p, ceiling, ref y, ref floor);
            return float.IsFinite(y);
        }

        /// <summary>
        /// Lane B616: whether the floor under a link's tip <paramref name="x"/> rises over its joint <paramref name="o"/>
        /// along a slope, and then how high a floor the link may lie on (<paramref name="ceiling"/>; else the joint's own
        /// height, as before). The slope is looked for once a tick, and again when the tip has moved on.
        /// </summary>
        private bool Climbs(ChainState st, int link, Vector3 x, Vector3 o, float worldScale, out float ceiling)
        {
            ceiling = o.y;
            if (!_slopedNear) return false;
            Vector3 moved = x - st.ClimbAt[link];
            float again = 0.25f * worldScale;
            if (st.ClimbTick[link] != _floorTick || moved.x * moved.x + moved.z * moved.z > again * again)
            {
                st.ClimbTick[link] = _floorTick;
                st.ClimbAt[link] = x;
                st.ClimbOn[link] = FollowFloor(o, x, worldScale, out st.ClimbFloor[link]);
            }
            if (!st.ClimbOn[link]) return false;
            float y = HeightAt(st.ClimbFloor[link], x) + FloorClearance * worldScale;
            if (y <= o.y) return false;
            ceiling = y;
            return true;
        }

        /// <summary>
        /// Lane B616: follows the floor from under the joint <paramref name="o"/> to under the tip <paramref name="x"/>. Each
        /// step's floor must go on from the last one's: under where that one leads (over a crest), or leading down to it
        /// itself (the foot of a ramp). A level floor higher than a level one is a ledge, never followed. True when the
        /// floor reached is above the joint.
        /// </summary>
        private bool FollowFloor(Vector3 o, Vector3 x, float worldScale, out Plane floor)
        {
            floor = default;
            if (!TryFloor(o, o.y, out Plane last, out float lastY)) return false;
            float run = Mathf.Sqrt((x.x - o.x) * (x.x - o.x) + (x.z - o.z) * (x.z - o.z));
            int steps = Mathf.Clamp(Mathf.CeilToInt(run / (1.7f * worldScale)), 1, 4);
            float stride = run / steps;
            Vector3 from = o;
            for (int s = 1; s <= steps; s++)
            {
                Vector3 p = Vector3.Lerp(o, x, s / (float)steps);
                float free = Mathf.Max(o.y, lastY);
                if (!TryFloor(p, free + MaxClimb * stride, out Plane next, out float y)) return false;
                if (y > o.y)
                {
                    bool sloped = last.normal.y < LevelNormal || next.normal.y < LevelNormal;
                    float slack = sloped ? 0.1f * worldScale + 0.25f * stride : 0f;
                    float leads = Mathf.Max(o.y, HeightAt(last, p)) + slack;
                    if (y > leads && HeightAt(next, from) > free + slack && !TryFloor(p, leads, out next, out y)) return false;
                }
                last = next;
                lastY = y;
                from = p;
            }
            floor = last;
            return lastY > o.y;
        }

        /// <summary>
        /// Lane B616: the footprint rule (<see cref="FootprintAbove"/>) where the floor under a link is not level. A slope is
        /// higher further up, which is no plate over the tip's floor: read as one, a 20-degree slope floated the train up to
        /// a unit over itself. So the link's middle raises the tip only as far as the straight link needs to pass over the
        /// floor there, and the tip's ends only by the mean of two opposite ones (on an even slope both give the floor under
        /// the tip). Heights only, never a triangle's plane carried to the tip: that jumps at every triangle's edge, and a
        /// train lying on uneven ground twitched with it. False where every floor under the link is level.
        /// </summary>
        private bool FootprintOnSlope(Plane floor, Vector3 x, Vector3 o, float r, float worldScale, float ceiling, bool climbs,
            ref float best, ref Plane top, out bool rose)
        {
            rose = false;
            Vector3 f = new Vector3(x.x - o.x, 0f, x.z - o.z);
            f = (f.sqrMagnitude > 1e-10f ? f.normalized : Vector3.forward) * r;
            Vector3 s = new Vector3(f.z, 0f, -f.x), m = o + (x - o) * 0.5f;
            Plane mid = FloorUnder(null, 0, m, ceiling, climbs);
            Plane f0 = FloorUnder(null, 0, x + f, ceiling, climbs), f1 = FloorUnder(null, 0, x - f, ceiling, climbs);
            Plane s0 = FloorUnder(null, 0, x + s, ceiling, climbs), s1 = FloorUnder(null, 0, x - s, ceiling, climbs);
            if (floor.normal.y >= LevelNormal && mid.normal.y >= LevelNormal && f0.normal.y >= LevelNormal
                && f1.normal.y >= LevelNormal && s0.normal.y >= LevelNormal && s1.normal.y >= LevelNormal) return false;
            float tie = Rooms3D.WalkFloor.TieHeight;
            float ym = HeightAt(mid, m);
            float y = Mathf.Min(ym, 2f * ym - (o.y - FloorClearance * worldScale - r));
            if (y > best + tie) { best = y; top = floor; rose = true; }
            y = 0.5f * (HeightAt(f0, x + f) + HeightAt(f1, x - f));
            if (y > best + tie) { best = y; top = floor; rose = true; }
            y = 0.5f * (HeightAt(s0, x + s) + HeightAt(s1, x - s));
            if (y > best + tie && !(SideLedgeLimit && y > best + r)) { best = y; top = floor; rose = true; }
            return true;
        }

        /// <summary>
        /// Lane B616: what pulls a link the floor carries. <paramref name="down"/> comes in straight down and leaves as the
        /// pull the floor's friction does not hold: into the floor, with the downhill part only past the friction's angle.
        /// <paramref name="outward"/>, the way the panel leans, turns to run along the floor. So a train lies on a slope as
        /// it lies on the level: behind her, whichever way she faces. A link hanging free of the floor is left alone, and
        /// one that just reaches it is taken over by degrees.
        /// </summary>
        private void HoldOnSlope(ChainState st, int link, Vector3 origin, float len, float worldScale, float dt, bool cut,
            ref Vector3 down, ref Vector3 outward)
        {
            if (!_hasFloor || _ragdollStep) return;
            Vector3 n = Vector3.zero, contact = Vector3.zero;
            float w = 0f;
            if (TryFloor(origin, origin.y, out Plane under, out float y))
            {
                n = under.normal;
                // a link whose tip just rests on the floor is held by it too, and the links after it lie along its line
                w = Mathf.Clamp01((len - (origin.y - y) * n.y) / (0.1f * len));
                contact = n;
                // the triangle its tip lies on is what holds it: friction along any other plane leaves a pull along the
                // ground (10 degrees off is more than the panel's lean), which kept a train in front of her after a turn
                // on uneven ground. The bend limit takes the eased mean of that one and the one under its joint.
                if (w > 0f && !cut && st.Initialized)
                {
                    bool climbs = Climbs(st, link, st.CurTip[link], origin, worldScale, out float ceiling);
                    if (TryFloor(st.CurTip[link], climbs ? ceiling : origin.y, out Plane tip, out _))
                    {
                        contact = tip.normal;
                        n = (n + tip.normal).normalized;
                    }
                }
            }
            if (cut || !st.Initialized || st.LieN[link] == Vector3.zero)
            {
                st.LieN[link] = n;
                st.LieW[link] = w;
            }
            else
            {
                float ease = 1f - Mathf.Exp(-dt / LieSeconds);
                if (n != Vector3.zero) st.LieN[link] = Vector3.Lerp(st.LieN[link], n, ease).normalized;
                st.LieW[link] += (w - st.LieW[link]) * ease;
            }
            n = contact != Vector3.zero ? contact : st.LieN[link];
            w = st.LieW[link];
            if (w <= 1e-3f || n == Vector3.zero || n.y > LevelNormal) return;
            float into = -Vector3.Dot(down, n);
            if (into <= 0f) return;
            Vector3 slide = down + n * into;
            float pull = slide.magnitude;
            float left = pull > 1e-6f ? Mathf.Max(0f, 1f - FloorFriction * into / pull) : 0f;
            down = Vector3.Lerp(down, slide * left - n * into, w);
            Vector3 along = outward - n * Vector3.Dot(outward, n);
            if (along.sqrMagnitude <= 1e-8f) return;
            along = along.normalized;
            // a link lying the other way (she turned round on the spot) leans harder until it has come round: the lean that
            // brings it round on the level is less than the dips of uneven ground hold, and the train stayed in front of her
            float lies = cut || !st.Initialized ? 1f : Vector3.Dot(st.CurTip[link] - origin, along) / len;
            float round = 1f + (LeanRound - 1f) * Mathf.Clamp01(0.9f - lies);
            outward = Vector3.Lerp(outward, along * (outward.magnitude * round), w);
        }

        /// <summary>
        /// Lane B616: the parent link's line that the bend limit measures <paramref name="link"/> from. Where a hanging
        /// link meets the floor, the next one bends to lie on it. On a slope the hanging one points partly downhill, so a
        /// link lying uphill was bent past the limit on a slope of a few degrees and the limit turned it round to
        /// downhill, a little every step. The hanging line is turned with the floor, so the bend is what it would be on the
        /// level; a parent that lies on the slope itself is already right.
        /// </summary>
        private Vector3 BendOnSlope(ChainState st, int link, Vector3 parent)
        {
            float w = st.LieW[link] * (1f - st.LieW[link - 1]);
            Vector3 n = st.LieN[link];
            if (_ragdollStep || w <= 1e-3f || n == Vector3.zero || n.y > LevelNormal) return parent;
            return Quaternion.Slerp(Quaternion.identity, Quaternion.FromToRotation(Vector3.up, n), w) * parent;
        }

        /// <summary>Lane B616: she walks when her drapes' roots move faster than this (units a second at scale 1; an idle's
        /// breathing is under 1): the floor lets a held train go at once.</summary>
        private const float GripBodySpeed = 3f;

        /// <summary>Lane B616: how long (seconds) she stands before the floor may hold the train: it comes to rest behind her
        /// first (B594 measured 1.0 to 2.2 s).</summary>
        private const float GripAfterSeconds = 1.5f;

        /// <summary>Lane B616: a lying joint that goes this far (units at scale 1) and comes back is twitching.</summary>
        private const float GripTwitch = 0.01f;

        private bool _gripPrimed;
        private float[] _gripRow = System.Array.Empty<float>();

        /// <summary>
        /// Lane B616: static friction. On uneven ground the seams, the bend limit and the floor can each want a lying joint
        /// a little elsewhere, and it went from one to the other every update, lying still. Once she has stood a while and
        /// the train lies behind her, a sheet with a joint that turns back on its last move is held (each update it goes
        /// half as far) until she moves. One hold for all the panels of a sheet: each joint then ends between
        /// where it was and where it would be. Root down, every link at its length and on the floor; the seams solve after
        /// it, as after the floor rest. No allocation once its row buffer has grown.
        /// </summary>
        private void GripFloor(float dt, bool cut)
        {
            bool primed = _gripPrimed && !cut;
            _gripPrimed = true;
            bool sheet = false;
            for (int c = 0; c < _chains.Length; c++)
            {
                if (!Grips(_chains[c])) continue;
                if (!_chains[c].OnSeam) GripGroup(c, c + 1, false, dt, primed);
                else if (!sheet) { sheet = true; GripGroup(0, _chains.Length, true, dt, primed); }
            }
        }

        private static bool Grips(ChainState st) => st.LinkCount > 0 && st.Spec.DrapeWithGravity && st.Transforms[0] != null;

        /// <summary>Lane B616: <see cref="GripFloor"/> for the chains <paramref name="from"/> to <paramref name="to"/>: one
        /// chain, or with <paramref name="sheet"/> those on seams.</summary>
        private void GripGroup(int from, int to, bool sheet, float dt, bool primed)
        {
            float slip = 1f, speed = 0f, stood = float.PositiveInfinity, behind = 0f, reach = 0f;
            bool twitches = false;
            int rows = 0;
            for (int c = from; c < to; c++) if (Grips(_chains[c]) && _chains[c].OnSeam == sheet) rows = Mathf.Max(rows, _chains[c].LinkCount);
            if (_gripRow.Length < rows) _gripRow = new float[rows];
            for (int i = 0; i < rows; i++) _gripRow[i] = 0f;
            for (int c = from; c < to; c++)
            {
                var st = _chains[c];
                if (!Grips(st) || st.OnSeam != sheet) continue;
                Vector3 root = st.Transforms[0].position;
                float ws = st.Transforms[0].lossyScale.magnitude / Mathf.Sqrt(3f);
                if (ws < 1e-5f || !float.IsFinite(ws)) ws = 1f;
                speed = Mathf.Max(speed, (root - st.GripRoot).magnitude / (dt * ws));
                st.GripRoot = root;
                slip = Mathf.Min(slip, st.Slip);
                stood = Mathf.Min(stood, st.Stood);
                if (!AuthoredOutward(st, out Vector3 lean)) lean = ComputeOutwardHorizontal(st, root, root);
                if (st.Transforms[st.LinkCount] != null) behind += Vector3.Dot(st.Transforms[st.LinkCount].position - root, lean);
                for (int i = 0; i < st.LinkCount; i++)
                {
                    Vector3 move = (st.Transforms[i + 1] != null ? st.Transforms[i + 1].position : st.GripAt[i]) - st.GripAt[i];
                    float went = Mathf.Min(move.magnitude, st.GripMove[i].magnitude);
                    twitches |= st.LieW[i] > 0.5f && went > GripTwitch * ws && Vector3.Dot(move, st.GripMove[i]) < 0f;
                    st.GripMove[i] = primed ? move : Vector3.zero;
                    // a row any panel of which touches the floor is held whole: the joint where the train comes down onto
                    // it lies only partly, and held by that part it went on moving and moved the rest
                    _gripRow[i] = Mathf.Max(_gripRow[i], Mathf.Clamp01(st.LieW[i] * 4f));
                    reach += st.RestLen[i] * ws;
                }
            }
            // while she stands it is only ever held more: let go by degrees, it swung back into the same going to and fro
            stood = !primed || speed > GripBodySpeed ? 0f : stood + dt;
            // not before it lies out behind her (after a turn on the spot it has to come round first)
            if (stood < GripAfterSeconds || behind < 0.5f * reach) slip = 1f;
            else if (twitches) slip = Mathf.Max(0.02f, slip * 0.5f);
            for (int c = from; c < to; c++)
            {
                var st = _chains[c];
                if (!Grips(st) || st.OnSeam != sheet) continue;
                st.Slip = slip;
                st.Stood = stood;
                for (int i = 0; i < st.LinkCount; i++)
                {
                    var bone = st.Transforms[i];
                    var tip = st.Transforms[i + 1];
                    if (bone == null || tip == null) continue;
                    Vector3 o = bone.position, t = tip.position;
                    float hold = (1f - slip) * _gripRow[i], len = (t - o).magnitude;
                    Vector3 dir = st.GripAt[i] + st.GripMove[i] * (1f - hold) - o;
                    if (primed && hold > 1e-3f && len > 1e-5f && dir.sqrMagnitude > 1e-10f)
                    {
                        float ws = bone.lossyScale.magnitude / Mathf.Sqrt(3f);
                        if (ws < 1e-5f || !float.IsFinite(ws)) ws = 1f;
                        Vector3 x = o + dir * (len / dir.magnitude);
                        OnFloor(st, i, ref x, o, len, ws, count: false);
                        // the joints after this one keep their lines, as in RestOnFloor; the last joint turns with its link
                        // (nothing sets its own turn again, so one kept every tick added up to a twist)
                        Quaternion keep = tip.rotation;
                        bone.rotation = Quaternion.FromToRotation(t - o, x - o) * bone.rotation;
                        if (i + 1 < st.LinkCount) tip.rotation = keep;
                        for (int k = i; k < st.LinkCount; k++) st.CurTip[k] += x - t;
                        st.Vel[i] *= 1f - hold;
                    }
                }
            }
        }

        /// <summary>Lane B616: where each lying joint ends the tick, for the next one's <see cref="GripFloor"/>.</summary>
        private void NoteGrip()
        {
            for (int c = 0; c < _chains.Length; c++)
            {
                var st = _chains[c];
                if (!Grips(st)) continue;
                for (int i = 0; i < st.LinkCount; i++)
                    if (st.Transforms[i + 1] != null) st.GripAt[i] = st.Transforms[i + 1].position;
            }
        }
    }
}
