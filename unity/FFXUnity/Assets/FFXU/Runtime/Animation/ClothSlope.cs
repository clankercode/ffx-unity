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
        // Each link has the rules only while a slope is under it (OnSlope): one lying on level floor beside a ramp, or on a
        // deck of bevelled plates, moves as it did.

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
                    bool slope = (j > 0 && (st.Sloped[j - 1] || st.Carried[j - 1])) || (j < st.LinkCount && st.Sloped[j]);
                    float now = Mathf.Max(st.Lift[j], 0f), held = slope ? st.LiftHeld[j] * keep : 0f;
                    // under a hundredth of the clearance a lift is gone
                    st.LiftHeld[j] = held > now && held > 0.01f * FloorClearance ? held : now;
                    if (st.LiftHeld[j] <= 0f) continue;
                    st.Lift[j] = st.LiftHeld[j];
                    _liftHeld = true;
                }
            }
        }

        /// <summary>Lane B616: a floor that slopes for less than this (horizontal units at scale 1) is an edge, not a slope: a
        /// deck plate's bevel (hiku19: 0.2 to 0.7) is met as a plate is (<see cref="FootprintAbove"/>).</summary>
        private const float SlopeMinRun = 1.25f;

        /// <summary>Lane B616: a floor tilted less than <see cref="SlopeMinTilt"/> (its normal's height: 3 degrees) is not a
        /// slope, and one tilted less than <see cref="SlopeGentleTilt"/> (7 degrees) only if its triangle rises by
        /// <see cref="SlopeMinRise"/> (units at scale 1). Up to 7 degrees the train lies behind her without these rules, and
        /// hiku19's walk mesh, facets of 1.5 to 5 degrees that rise 0.2 to 0.27 under its level plates, moved the resting
        /// train with them.</summary>
        private const float SlopeMinTilt = 0.99863f, SlopeGentleTilt = 0.99255f, SlopeMinRise = 0.3f;

        /// <summary>Lane B616: a link or skin sample that has moved less than this (units at scale 1) since its floor was
        /// found lies on the same floor.</summary>
        private const float GroundStill = 0.03f;

        /// <summary>Lane B616: whether a floor near the character is not level (with each gather), and whether a link has to
        /// look for a slope at all this tick (a moving piece near may be one).</summary>
        private bool _slopedGather, _slopedNear;
        /// <summary>Lane B616: a moving piece of the drawn floor is near (its floors are found again every tick).</summary>
        private bool _movingNear;
        /// <summary>Lane B616: times a link was found on a slope this tick (0: no slope rule runs).</summary>
        private int _slopeLinks;
        /// <summary>Lane B616: the last <see cref="FloorUnder"/> found a floor (else it gave the root's plane).</summary>
        private bool _floorFound;

        /// <summary>
        /// Lane B616: the ground that stands in where a search finds no floor (past the walk mesh, over an edge), for
        /// the link being worked on. For a train on level floor it is the plane under her feet, as before. That plane
        /// is wrong for a link on a slope or hanging from one that is (<see cref="Carries"/>): carried past the far
        /// edge of a landing it passes over the link (it threw the hem up, or held it in the air), and with her at the
        /// foot of stairs it lies units under a panel on the treads, which fell to it and was put back (live hiku19).
        /// There it is the floor under the link's joint, and with none there the link above's
        /// (<see cref="ChainState.Stand"/>).
        /// </summary>
        private Plane _stand;
        /// <summary>Lane B616: <see cref="_stand"/> is the link's own (<see cref="Carries"/>).</summary>
        private bool _carry;
        /// <summary>Lane B616: the last <see cref="TryFloor"/> found no floor and gave <see cref="_stand"/>.</summary>
        private bool _stoodIn;

        /// <summary>Lane B616: the last <see cref="FloorUnder"/> found no floor for a link with its own stand-in
        /// (<see cref="_carry"/>), and that one passes over <paramref name="ceiling"/> at <paramref name="p"/>: it is
        /// not under it. (For a train on level floor the plane under her feet stands in whatever its height, as
        /// before.)</summary>
        private bool StandsOver(Plane plane, Vector3 p, float ceiling) => !_floorFound && _slopedNear
            && _carry && HeightAt(plane, p) > ceiling + Rooms3D.WalkFloor.TieHeight;

        /// <summary>Lane B616: whether a missing floor at <paramref name="link"/> is stood in for by the ground of the
        /// link itself: she stands on a slope, or the link or one above it in its panel is on one.</summary>
        private bool Carries(ChainState st, int link) =>
            _slopedNear && (_floor.normal.y < SlopeMinTilt || st.Sloped[link] || st.Carried[link]);

        /// <summary>Lane B616: takes <paramref name="link"/>'s stand-in as <see cref="_stand"/>.</summary>
        private void TakeStand(ChainState st, int link)
        {
            _carry = Carries(st, link);
            _stand = _carry ? st.Stand[link] : _floor;
        }

        /// <summary>The highest floor under <paramref name="p"/> no higher than <paramref name="ceiling"/>, the floors up a
        /// slope among them; false with none. <paramref name="slope"/>: it slopes for at least <see cref="SlopeMinRun"/>.
        /// </summary>
        /// <param name="standIn">Where there is none <see cref="_stand"/> does, as it does for the floor rule
        /// (<see cref="FloorUnder"/>): else a link lying on it had no slope under it.</param>
        private bool TryFloor(Vector3 p, float ceiling, float worldScale, out Plane floor, out float y, out bool slope,
            bool standIn = true)
        {
            floor = default;
            slope = false;
            y = float.NegativeInfinity;
            Vector3[]? tris = null;
            int at = -1;
            if (_nearCount > 0 && _nearGrid.TryPlaneUnder(p, ceiling, -1, out floor, out at, high: true))
            {
                y = HeightAt(floor, p);
                tris = _nearTris;
            }
            if (Rooms3D.WalkFloor.TryDrawnAbove(p, ceiling, ref y, ref floor, out var drawn, out int hit)) { tris = drawn; at = hit; }
            _stoodIn = tris == null || !float.IsFinite(y);
            if (_stoodIn)
            {
                floor = _stand;
                y = HeightAt(_stand, p);
                // its triangle is not at hand to ask how far it rises, so it counts from the tilt that needs no rise
                slope = _stand.normal.y < SlopeGentleTilt;
                return standIn && y <= ceiling;
            }
            float up = floor.normal.y;
            if (up >= SlopeMinTilt) return true;
            float run = Rooms3D.FloorTris.SlopeRun(tris![at], tris[at + 1], tris[at + 2]);
            slope = run >= SlopeMinRun * worldScale
                ? up < SlopeGentleTilt || run * Mathf.Sqrt(1f - up * up) >= SlopeMinRise * worldScale * up
                : up < SlopeGentleTilt && GoesOn(p, y, floor.normal, worldScale);
            return true;
        }

        /// <summary>Lane B616: the highest step of drawn stairs (units at scale 1; hiku19's are 2).</summary>
        private const float TreadRise = 2.5f;

        /// <summary>Lane B616: the walk mesh's ramps through drawn stairs near her, taken out of the gathered floor
        /// (<see cref="SetStairsApart"/>).</summary>
        private Vector3[] _stairTris = new Vector3[24];
        private int _stairCount;

        /// <summary>
        /// Lane B616: with each gather, takes the walk mesh's ramps that run through drawn stairs out of the floor.
        /// Ramp and treads are the highest floor in turn, every unit or two: half a panel climbed the ramp, half could
        /// not climb the treads, and the train went up and down 2 to 4 units while she stood (live hiku19). Cloth lies
        /// on the treads, which are what is seen; the ramp still says how the stairs slope, for the friction that holds
        /// the train on them (<see cref="ChainState.Stairs"/>). No allocation once the array has grown.
        /// </summary>
        private void SetStairsApart(float worldScale)
        {
            _stairCount = 0;
            if (!Rooms3D.WalkFloor.HasDrawn) return;
            int kept = 0;
            for (int i = 0; i + 2 < _nearCount; i += 3)
            {
                Vector3 a = _nearTris[i], b = _nearTris[i + 1], c = _nearTris[i + 2];
                if (ThroughTreads(a, b, c, worldScale))
                {
                    Rooms3D.FloorTris.Add(ref _stairTris, ref _stairCount, a, b, c);
                    continue;
                }
                _nearTris[kept++] = a;
                _nearTris[kept++] = b;
                _nearTris[kept++] = c;
            }
            _nearCount = kept;
        }

        /// <summary>Lane B616: whether a walk triangle slopes while the drawn floor at it, a step over or under it at
        /// most, is level: at four of five places spread over it.</summary>
        private static bool ThroughTreads(Vector3 a, Vector3 b, Vector3 c, float worldScale)
        {
            Vector3 n = Vector3.Cross(b - a, c - a);
            if (Mathf.Abs(n.y) >= SlopeGentleTilt * n.magnitude
                || Rooms3D.FloorTris.SlopeRun(a, b, c) < SlopeMinRun * worldScale) return false;
            const int Rows = 5, Places = Rows * (Rows + 1) / 2;
            float most = TreadRise * worldScale;
            int level = 0;
            for (int i = 0; i < Rows; i++)
                for (int k = 0; k < Rows - i; k++)
                {
                    Vector3 p = a + (b - a) * ((i + 1f / 3f) / Rows) + (c - a) * ((k + 1f / 3f) / Rows);
                    float best = float.NegativeInfinity;
                    Plane drawn = default;
                    if (Rooms3D.WalkFloor.TryDrawnAbove(p, p.y + most, ref best, ref drawn)
                        && drawn.normal.y >= SlopeMinTilt && p.y - best <= most) level++;
                }
            return level * 5 >= Places * 4;
        }

        /// <summary>Lane B616: the highest ramp through stairs (<see cref="SetStairsApart"/>) at <paramref name="p"/>
        /// no higher than <paramref name="ceiling"/>.</summary>
        private bool TryStairs(Vector3 p, float ceiling, out Plane ramp)
        {
            ramp = default;
            return _stairCount > 0
                && Rooms3D.WalkFloor.TryPlaneUnderIn(_stairTris, _stairCount, p, ceiling, -1, out ramp, out _);
        }

        /// <summary>Lane B616: the highest ground near (every gathered triangle, the floors up a slope among them), and
        /// the highest of it within <see cref="_closeReach"/> of where the gather was made.</summary>
        private float _groundTop, _closeTop, _closeReach;
        /// <summary>Lane B616: the last <see cref="OnSlope"/> link hangs too high to touch any ground
        /// (<see cref="HangsFree"/>).</summary>
        private bool _hangsFree;

        /// <summary>Lane B616: how wide the ground close by her is taken (units at scale 1): what hangs from her
        /// waist.</summary>
        private const float CloseReach = 6f;

        /// <summary>Lane B616: <see cref="_groundTop"/> and <see cref="_closeTop"/>, with each gather.</summary>
        private void MeasureGround(Vector3 at, float worldScale)
        {
            _closeReach = CloseReach * worldScale;
            _groundTop = _closeTop = float.NegativeInfinity;
            for (int i = 0; i + 2 < _nearCount; i += 3)
                Rooms3D.FloorTris.Tops(_nearTris[i], _nearTris[i + 1], _nearTris[i + 2], at, _closeReach, ref _groundTop, ref _closeTop);
            for (int i = 0; i + 2 < _stairCount; i += 3)
                Rooms3D.FloorTris.Tops(_stairTris[i], _stairTris[i + 1], _stairTris[i + 2], at, _closeReach, ref _groundTop, ref _closeTop);
            Rooms3D.WalkFloor.DrawnTops(at, _nearReach, _nearReach, MaxClimb, _closeReach, ref _groundTop, ref _closeTop);
        }

        /// <summary>Lane B616: links that hang over all the ground near are not surveyed (off only in the test that
        /// compares the two).</summary>
        internal static bool SkipHanging = true;
        /// <summary>Lane B616, for tests: how often this tick looked for a slope under a link
        /// (<see cref="Survey"/>).</summary>
        internal int LastSlopeSurveys { get; private set; }
        /// <summary>Lane B616, for tests: links a slope has a hold on (<see cref="ChainState.LieW"/>).</summary>
        internal int SlopeHeldLinks
        {
            get
            {
                int n = 0;
                foreach (var st in _chains)
                    for (int i = 0; i < st.LinkCount; i++) if (st.LieW[i] != 0f || st.LieN[i] != Vector3.zero) n++;
                return n;
            }
        }

        /// <summary>Lane B616: whether a link from <paramref name="o"/> ends above all the ground it could be over: a
        /// survey would find no slope within its reach (<see cref="Survey"/>), so none is made. A moving piece may be
        /// anywhere.
        /// </summary>
        private bool HangsFree(Vector3 o, float len, float worldScale)
        {
            if (_movingNear || !SkipHanging) return false;
            float low = o.y - len - worldScale;
            if (low > _groundTop) return true;
            float dx = o.x - _nearAt.x, dz = o.z - _nearAt.z, room = _closeReach - len;
            return low > _closeTop && room > 0f && dx * dx + dz * dz <= room * room;
        }

        /// <summary>
        /// Lane B616: whether the slope of a triangle too short to be one goes on past it, up or down, for
        /// <see cref="SlopeMinRun"/>, tilted the same way: a hillside in small triangles does; a plate's bevel ends in a
        /// level, and a flight of plates only climbs as much.
        /// </summary>
        private bool GoesOn(Vector3 p, float y, Vector3 n, float worldScale)
        {
            float h = Mathf.Sqrt(n.x * n.x + n.z * n.z), run = SlopeMinRun * worldScale, rise = run * h / n.y;
            Vector3 up = new Vector3(-n.x / h, 0f, -n.z / h) * run;
            return (Same(0.5f) && Same(1f)) || (Same(-0.5f) && Same(-1f));

            bool Same(float share)
            {
                Vector3 at = p + up * share;
                float want = y + rise * share, slack = 0.2f * rise, best = float.NegativeInfinity;
                Plane found = default;
                if (_nearCount > 0 && _nearGrid.TryPlaneUnder(at, want + slack, -1, out found, out _, high: true))
                    best = HeightAt(found, at);
                Rooms3D.WalkFloor.TryDrawnAbove(at, want + slack, ref best, ref found);
                // within about ten degrees
                return best >= want - slack && Vector3.Dot(found.normal, n) > 0.985f;
            }
        }

        /// <summary>
        /// Lane B616: whether the slope rules are for this link: a slope lies under its joint <paramref name="o"/>, its tip
        /// <paramref name="x"/> or between them, near enough for it to touch. Looked for (<see cref="Survey"/>) when the link
        /// has moved since the last tick, and within one when its tip has gone a quarter unit. No allocation.
        /// </summary>
        private bool OnSlope(ChainState st, int link, Vector3 x, Vector3 o, float len, float worldScale)
        {
            _hangsFree = false;
            if (!_slopedNear)
            {
                _stand = _floor;
                _carry = st.Sloped[link] = st.Carried[link] = false;
                return false;
            }
            st.Carried[link] = link > 0 && (st.Sloped[link - 1] || st.Carried[link - 1]);
            if (HangsFree(o, len, worldScale))
            {
                _hangsFree = true;
                _stand = _floor;
                _carry = st.Sloped[link] = false;
                st.Rises[link] = false;
                st.SurveyGather[link] = -1;
                st.Stairs[link] = default;
                return false;
            }
            Vector3 dx = x - st.SurveyX[link], d0 = o - st.SurveyO[link];
            bool same = st.SurveyGather[link] == _nearGather;
            if (same && st.SurveyTick[link] == _floorTick)
                same = dx.x * dx.x + dx.z * dx.z <= 0.0625f * worldScale * worldScale;
            else if (same)
            {
                float still = GroundStill * GroundStill * worldScale * worldScale;
                same = !_movingNear && dx.sqrMagnitude <= still && d0.sqrMagnitude <= still;
            }
            if (!same)
            {
                st.SurveyGather[link] = _nearGather;
                st.SurveyTick[link] = _floorTick;
                st.SurveyO[link] = o;
                st.SurveyX[link] = x;
                bool carry = _floor.normal.y < SlopeMinTilt || st.Carried[link];
                LastSlopeSurveys++;
                _stand = carry && link > 0 && st.SurveyGather[link - 1] == _nearGather ? st.Stand[link - 1] : _floor;
                Survey(o, x, len, worldScale, carry, out st.JointFloor[link], out st.TipFloor[link],
                    out st.Sloped[link], out st.Rises[link], out st.Stand[link]);
                // stairs hold the train as the slope through them would; what it lies on is their treads
                st.Stairs[link] = default;
                if (!st.Sloped[link] && (TryStairs(x, o.y + MaxClimb * len, out Plane ramp) || TryStairs(o, o.y, out ramp)))
                    st.Stairs[link] = ramp;
            }
            TakeStand(st, link);
            if (st.Sloped[link]) _slopeLinks++;
            return st.Sloped[link];
        }

        /// <summary>
        /// Lane B616: for a link on a slope or hanging from one that is (after <see cref="OnSlope"/>), whether the
        /// floor under its tip <paramref name="x"/> rises over its joint <paramref name="o"/>, and then how high a
        /// floor the link may lie on (<paramref name="ceiling"/>; else the joint's own height, as before). A tip that
        /// already lies on a floor over its joint keeps it while there is one at that height, whether or not this
        /// tick's survey reached it: live hiku19, a panel up the stairs was let fall 2 to 4 units and put back every 3
        /// to 5 updates.
        /// </summary>
        private bool Climbs(ChainState st, int link, Vector3 x, Vector3 o, float worldScale, out float ceiling)
        {
            ceiling = o.y;
            if (!_slopedNear || !(st.Sloped[link] || st.Carried[link])) return false;
            float clear = FloorClearance * worldScale;
            float y = st.Rises[link] ? HeightAt(st.TipFloor[link], x) + clear : float.NegativeInfinity;
            if (y <= o.y)
            {
                if (!_noted || _floorTick - st.ClimbTick[link] > 1) return false;
                float dx = x.x - st.GripAt[link].x, dz = x.z - st.GripAt[link].z;
                float most = st.ClimbY[link] + ClimbKeep * worldScale + MaxClimb * Mathf.Sqrt(dx * dx + dz * dz);
                if (most <= o.y || !TryFloor(x, most, worldScale, out _, out y, out _, standIn: false)) return false;
                y += clear;
                if (y <= o.y) return false;
            }
            st.ClimbTick[link] = _floorTick;
            st.ClimbY[link] = y - clear;
            ceiling = y;
            return true;
        }

        /// <summary>Lane B616: how much higher than where its tip lies (units at scale 1) a floor over a link's joint
        /// still is the one it lies on.</summary>
        private const float ClimbKeep = 0.25f;

        /// <summary>Lane B616: how fast (units a second at scale 1) a floor may lift a link's tip, besides what the
        /// steepest slope rises under it as it moves (<see cref="MaxClimb"/>).</summary>
        private const float RiseSpeed = 20f;

        /// <summary>Lane B616: this tick's and the last one's joints are at hand (<see cref="NoteGrip"/>).</summary>
        private bool _noted;
        private float _stepDt;

        /// <summary>
        /// Lane B616: with a slope or stairs near, a floor a link meets from below lifts it onto itself by degrees, not
        /// by units in one update (a panel over a step's or the platform's edge went up and fell off it again, live
        /// hiku19): the plane is lowered to what the tip can reach this tick from where it was at the last one's end
        /// (against the world or its joint, whichever is higher: she may walk up or kneel). True when it was lowered.
        /// </summary>
        private bool RiseByDegrees(ChainState st, int link, Vector3 x, Vector3 o, float len, float clear, float worldScale,
            ref Plane floor)
        {
            if (!_noted || !Grips(st)) return false;
            Vector3 joint = link > 0 ? st.GripAt[link - 1] : st.GripRoot, line = st.GripAt[link] - joint;
            float was = line.magnitude;
            if (was < 1e-5f) return false;
            // the last link is tested at its hem, past its joint (OnFloor)
            line *= len / was;
            Vector3 tip = joint + line;
            float dx = x.x - tip.x, dz = x.z - tip.z;
            float most = Mathf.Max(tip.y, o.y + line.y) + RiseSpeed * worldScale * _stepDt + MaxClimb * Mathf.Sqrt(dx * dx + dz * dz);
            float over = HeightAt(floor, x) + clear / Mathf.Max(floor.normal.y, 0.1f) - most;
            if (!(over > 0f) || !float.IsFinite(over)) return false;
            floor = new Plane(floor.normal, new Vector3(x.x, HeightAt(floor, x) - over, x.z));
            return true;
        }

        /// <summary>
        /// Lane B616: follows the floor from under the joint <paramref name="o"/> to under the tip
        /// <paramref name="x"/>. Each step's floor must go on from the last one's: under where that one leads (over a
        /// crest), or leading down to it itself (the foot of a ramp). A level floor higher than a level one is a ledge,
        /// never followed. <paramref name="sloped"/>: some floor on the way slopes; <paramref name="rises"/>: the floor
        /// reached is above the joint. A floor out of the link's reach is none. <paramref name="ground"/>: the floor
        /// under the joint, or with none <see cref="_stand"/> as it came in (the link above's with
        /// <paramref name="carry"/>).
        /// </summary>
        private void Survey(Vector3 o, Vector3 x, float len, float worldScale, bool carry, out Plane joint, out Plane tip,
            out bool sloped, out bool rises, out Plane ground)
        {
            joint = tip = default;
            sloped = rises = false;
            ground = _stand;
            // the tip is at most the link's length under the joint: a slope further down is not one it lies on (hiku19: a
            // panel over the deck's edge, the hull 55 units under it)
            float reach = o.y - len - worldScale;
            if (!TryFloor(o, o.y, worldScale, out Plane last, out float lastY, out bool slope))
            {
                if (TryFloor(x, o.y, worldScale, out Plane only, out float onlyY, out slope))
                {
                    tip = only;
                    sloped = slope && onlyY >= reach;
                }
                return;
            }
            if (!_stoodIn)
            {
                ground = last;
                if (carry || slope) _stand = last;
            }
            // and the floor under the tip at most that much climb higher than the one under the joint: over a deep gap the
            // joint has no floor, and the tip may still lie on one
            bool followed = lastY >= reach - MaxClimb * len;
            if (followed) joint = last;
            sloped = slope && lastY >= reach;
            float run = Mathf.Sqrt((x.x - o.x) * (x.x - o.x) + (x.z - o.z) * (x.z - o.z));
            int steps = Mathf.Clamp(Mathf.CeilToInt(run / (1.7f * worldScale)), 1, 4);
            float stride = run / steps;
            Vector3 from = o;
            for (int s = 1; s <= steps && followed; s++)
            {
                Vector3 p = Vector3.Lerp(o, x, s / (float)steps);
                float free = Mathf.Max(o.y, lastY);
                if (!TryFloor(p, free + MaxClimb * stride, worldScale, out Plane next, out float y, out slope)) { followed = false; break; }
                if (y > o.y)
                {
                    bool tilted = last.normal.y < LevelNormal || next.normal.y < LevelNormal;
                    float slack = tilted ? 0.1f * worldScale + 0.25f * stride : 0f;
                    float leads = Mathf.Max(o.y, HeightAt(last, p)) + slack;
                    if (y > leads && HeightAt(next, from) > free + slack)
                        followed = TryFloor(p, leads, worldScale, out next, out y, out slope);
                }
                if (!followed) break;
                sloped |= slope && y >= reach;
                last = next;
                lastY = y;
                from = p;
            }
            if (followed)
            {
                tip = last;
                rises = lastY > o.y;
            }
            else if (TryFloor(x, o.y, worldScale, out Plane under, out float underY, out slope))
            {
                tip = under;
                sloped |= slope && underY >= reach;
            }
        }

        /// <summary>Lane B616: whether the link that carries skin entry <paramref name="b"/> is on a slope this tick.</summary>
        private bool SlopedBone(SkinBone[] bones, int b)
        {
            if (b < 0) return false;
            var sb = bones[b];
            return sb.Chain >= 0 && sb.Link >= 0 && _chains[sb.Chain].Sloped[sb.Link];
        }

        /// <summary>
        /// Lane B616: the footprint rule (<see cref="FootprintAbove"/>) where the floor under a link is not level. A slope is
        /// higher further up, which is no plate over the tip's floor: read as one, a 20-degree slope floated the train up to
        /// a unit over itself. So the link's middle raises the tip only as far as the straight link needs to pass over the
        /// floor there, and the tip's ends only by the mean of two opposite ones (on an even slope both give the floor under
        /// the tip). Heights only, never a triangle's plane carried to the tip: that jumps at every triangle's edge, and a
        /// train lying on uneven ground twitched with it. False where every floor under the link is level.
        /// </summary>
        private bool FootprintOnSlope(Plane floor, Vector3 x, Vector3 o, float r, float worldScale, float ceiling,
            ref float best, ref Plane top, out bool rose)
        {
            rose = false;
            Vector3 f = new Vector3(x.x - o.x, 0f, x.z - o.z);
            f = (f.sqrMagnitude > 1e-10f ? f.normalized : Vector3.forward) * r;
            Vector3 s = new Vector3(f.z, 0f, -f.x), m = o + (x - o) * 0.5f;
            bool level = floor.normal.y >= LevelNormal;
            float tie = Rooms3D.WalkFloor.TieHeight, y = float.NegativeInfinity, was = best;
            if (Sample(m, 0f, out float ym)) y = Mathf.Min(ym, 2f * ym - (o.y - FloorClearance * worldScale - r));
            // up a slope the end further up is higher than the tip may be: each end has the climb to it. An end over no floor
            // says nothing (the root's plane stood in for it, and on a steep climb lifted the tip half a unit).
            bool ends = Sample(x + f, r, out float f0) & Sample(x - f, r, out float f1);
            bool sides = Sample(x + s, r, out float s0) & Sample(x - s, r, out float s1);
            if (level) return false;
            if (y > best + tie) { best = y; rose = true; }
            if (ends && 0.5f * (f0 + f1) > best + tie) { best = 0.5f * (f0 + f1); rose = true; }
            y = 0.5f * (s0 + s1);
            if (sides && y > best + tie && !(SideLedgeLimit && y > (rose ? best : was) + r)) { best = y; rose = true; }
            if (rose) top = floor;
            return true;

            bool Sample(Vector3 p, float away, out float h)
            {
                if (!TryFloor(p, ceiling + MaxClimb * away, worldScale, out Plane q, out h, out _, standIn: false)) return false;
                // a level floor over the ceiling is a ledge
                if (h > ceiling && q.normal.y >= LevelNormal
                    && !TryFloor(p, ceiling, worldScale, out q, out h, out _, standIn: false)) return false;
                level &= q.normal.y >= LevelNormal;
                return true;
            }
        }

        /// <summary>
        /// Lane B616: what pulls a link the floor carries. <paramref name="down"/> comes in straight down and leaves as the
        /// pull the floor's friction does not hold: into the floor, with the downhill part only past the friction's angle.
        /// <paramref name="outward"/>, the way the panel leans, turns to run along the floor. So a train lies on a slope as
        /// it lies on the level: behind her, whichever way she faces. A link hanging free of the floor is left alone, and
        /// one that just reaches it is taken over by degrees. True when the slope has a hold on the link.
        /// </summary>
        private bool HoldOnSlope(ChainState st, int link, Vector3 origin, float len, float worldScale, float dt, bool cut,
            ref Vector3 down, ref Vector3 outward)
        {
            if (!_hasFloor || _ragdollStep) return false;
            bool known = !cut && st.Initialized;
            Vector3 at = known ? st.CurTip[link] : origin;
            bool slope = OnSlope(st, link, at, origin, len, worldScale);
            Plane stairs = _slopedNear && !slope ? st.Stairs[link] : default;
            bool treads = stairs.normal.y > 0f;
            if (treads) { slope = true; _slopeLinks++; }
            // off the slope its hold is let go by degrees too
            if (!slope && (!known || st.LieW[link] <= 1e-3f))
            {
                st.LieN[link] = Vector3.zero;
                st.LieW[link] = 0f;
                return false;
            }
            Vector3 n = Vector3.zero, contact = Vector3.zero;
            float w = 0f;
            Plane under = treads ? stairs : st.JointFloor[link].normal.y > 0f ? st.JointFloor[link] : st.TipFloor[link];
            if (slope && under.normal.y > 0f)
            {
                n = contact = under.normal;
                // a link whose tip just rests on the floor is held by it too, and the links after it lie along its line
                // (a tread is up to a step over the ramp through the stairs)
                float step = treads ? TreadRise * worldScale : 0f;
                w = Mathf.Clamp01((len + step - under.GetDistanceToPoint(origin)) / (0.1f * len));
                // the triangle its tip lies on is what holds it: friction along any other plane leaves a pull along the
                // ground (10 degrees off is more than the panel's lean), which kept a train in front of her after a turn
                // on uneven ground. The bend limit takes the eased mean of that one and the one under its joint.
                Plane tip = treads ? stairs : st.TipFloor[link];
                if (w > 0f && known && tip.normal.y > 0f)
                {
                    contact = tip.normal;
                    n = (n + tip.normal).normalized;
                    // the tip's own height over it: a link hanging beside a steep slope is near it, not on it
                    float gap = tip.GetDistanceToPoint(at) - step - FloorClearance * worldScale - LinkSkinR(st, link) * worldScale;
                    w = Mathf.Min(w, Mathf.Clamp01(1.5f - gap / (0.1f * len)));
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
            if (w <= 1e-3f || n == Vector3.zero || n.y > LevelNormal) return w > 1e-3f;
            float into = -Vector3.Dot(down, n);
            if (into <= 0f) return true;
            Vector3 slide = down + n * into;
            float pull = slide.magnitude;
            float left = pull > 1e-6f ? Mathf.Max(0f, 1f - FloorFriction * into / pull) : 0f;
            down = Vector3.Lerp(down, slide * left - n * into, w);
            Vector3 along = outward - n * Vector3.Dot(outward, n);
            if (along.sqrMagnitude <= 1e-8f) return true;
            along = along.normalized;
            // a link lying the other way (she turned round on the spot) leans harder until it has come round: the lean that
            // brings it round on the level is less than the dips of uneven ground hold, and the train stayed in front of her
            float lies = cut || !st.Initialized ? 1f : Vector3.Dot(st.CurTip[link] - origin, along) / len;
            float round = 1f + (LeanRound - 1f) * Mathf.Clamp01(0.9f - lies);
            outward = Vector3.Lerp(outward, along * (outward.magnitude * round), w);
            return true;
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
        /// the train lies behind her, a sheet with a joint that turns back on its last move is held (each 60th of a second it
        /// goes half as far) until she moves. One hold for all the panels of a sheet: each joint then ends between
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
            else if (twitches) slip = Mathf.Max(0.02f, slip * Mathf.Pow(0.5f, dt * 60f));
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

        /// <summary>Lane B616: where each lying joint ends the tick, for the next one's <see cref="GripFloor"/> and
        /// <see cref="RiseByDegrees"/>.</summary>
        private void NoteGrip()
        {
            _noted = true;
            for (int c = 0; c < _chains.Length; c++)
            {
                var st = _chains[c];
                if (!Grips(st)) continue;
                st.GripRoot = st.Transforms[0].position;
                for (int i = 0; i < st.LinkCount; i++)
                    if (st.Transforms[i + 1] != null) st.GripAt[i] = st.Transforms[i + 1].position;
            }
        }
    }
}
