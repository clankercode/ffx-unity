// FFXU (lane B616, wedding-train-slope-friction): owner, build 301, omeg00: "it clips and acts weirdly on sloped terrain
// ... when facing looking downhill, for example, the train will like slide down in front of her, which is unrealistic."
// The wedding dress's train (ClothChainRulesTests.Fabric's c121 panels) on a sloped floor of small triangles, as a room's
// are: she comes in facing down, up or across the slope, stands, walks on, stops and turns round.
#nullable enable
using System;
using System.Collections.Generic;
using FFXU.Runtime.Allocation;
using FFXU.Runtime.Animation;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests.EditMode
{
    public sealed partial class ClothChainRulesTests
    {
        /// <summary>Which way she faces on the slope.</summary>
        internal enum Facing { Downhill, Uphill, Across }

        /// <summary>How much of <see cref="SlopeTrain"/>'s walk is played: to the end of the stand after the stop, or of the one
        /// after she turned round. A case that judges nothing of the turn stops before it.</summary>
        internal enum Until { Stop, Turned }

        /// <summary>What <see cref="SlopeTrain"/> measured. Distances are in units (Yuna stands 14.3), "behind" is along the
        /// floor away from the way she faces, from her root.</summary>
        internal struct SlopeMotion
        {
            /// <summary>The mean place behind her of the train's lying joints (each panel's last three): at the end of the
            /// stand after the cut, the least while she walks straight on, at the end of the stand after the stop, and at the
            /// end of the stand after she turned round on the spot.</summary>
            public float CutBehind, WalkBehind, StopBehind, TurnBehind;
            /// <summary>The furthest any of those joints is in front of her root in the same four parts.</summary>
            public float CutFront, WalkFront, StopFront, TurnFront;
            /// <summary>How far the lying joints' mean lies to her downhill side, facing across, at the end of the stop.</summary>
            public float StopDownhill;
            /// <summary>The furthest a train joint moves over the last second and a half of the stand after the stop.</summary>
            public float Creep;
            /// <summary>The largest there-and-back of a joint from one update to the next over that time.</summary>
            public float Twitch;
            /// <summary>The deepest a drawn vertex of the train is under the floor under it, from a second after the cut to
            /// the turn, and from the turn on (she spins half round in 0.4 s and the train is flung after her).</summary>
            public float Under, UnderTurn;
            /// <summary>The largest share a link is longer than its rest, and a seam than its authored gap.</summary>
            public float LinkMax, SeamMax;
            /// <summary><see cref="SeamMax"/> up to the turn on the spot (which stretches the seams on the level too).</summary>
            public float SeamWalk;
            /// <summary>Every train joint's place in every update, folded into one number: equal only for equal motion.</summary>
            public ulong Path;
            /// <summary>Walking straight on: the largest there-and-back of a joint from one update to the next, against her.</summary>
            public float WalkBack;
            /// <summary>The highest a lying joint is over the floor under it (square to it) at the end of each stand, and walking.</summary>
            public float Over, WalkOver;
            /// <summary>At the end of the stands, the highest a panel's last joint is over the floor or, past a drawn floor's
            /// edge, over where it would go on.</summary>
            public float TipOver;
            public string UnderAt;
        }

        /// <summary>
        /// Lane B616: the wedding train on a slope of <paramref name="deg"/> degrees, in 4-unit triangles. She is cut in facing
        /// <paramref name="facing"/>, stands <paramref name="stand"/> s, walks straight on 1.5 s at <paramref name="walk"/> units a second (0: she goes
        /// on standing, and no time is spent on it), stops and stands <paramref name="rest"/> s (on bumps and across a slope the
        /// train is not at rest before 2.5 s; 2.5 s where she never walked), turns round on the spot in 0.4 s and stands
        /// <paramref name="lastS"/> s; <paramref name="until"/> ends it earlier, and so does <paramref name="seen"/> once it is true of what was
        /// measured so far (a run that only has to show a fault ends when it has). With <paramref name="bump"/> the drawn floor over the
        /// walk mesh rises and falls by it (cobbles, uneven ground); <paramref name="shape"/> (height at x, z;
        /// its bends on whole 4 units) is the walk mesh instead of the even slope, <paramref name="there"/> leaves out the floor's 4-unit
        /// squares (by their middle) it is false for, and <paramref name="drawnToo"/> draws the same floor; <paramref name="cell"/> is the walk mesh's
        /// square, <paramref name="margin"/> how far the floor goes on round her way: the cloth gathers the floor within 39 units
        /// of her and every tick reads all there is, so more changes nothing and costs most of the tick. Game time;
        /// <paramref name="speed"/> 2 is x2.
        /// </summary>
        internal static SlopeMotion SlopeTrain(float deg, Facing facing, float walk = 30f, int speed = 1, float bump = 0f,
            string? trace = null, Func<float, float, float>? shape = null, Func<float, float, bool>? there = null,
            bool drawnToo = false, float cell = 4f, Until until = Until.Turned, float margin = 40f, float rest = 4f,
            Func<SlopeMotion, bool>? seen = null, float stand = 1.5f, float lastS = 2.5f)
        {
            // the slope runs down toward -z; she faces -z at yaw 0
            float tan = Mathf.Tan(deg * Mathf.Deg2Rad);
            float yaw0 = facing == Facing.Downhill ? 0f : facing == Facing.Uphill ? 180f : 90f;
            float Walk(float x, float z) => shape != null ? shape(x, z) : z * tan;
            float Drawn(float x, float z) => z * tan + bump * (1f + Mathf.Sin(x * 0.55f) * Mathf.Sin(z * 0.7f));
            Vector3 way = Quaternion.Euler(0f, yaw0, 0f) * Vector3.back * (walk * 1.5f);
            Vector3[] Grid(Func<float, float, float> h, float size)
            {
                var t = new List<Vector3>();
                int From(float end) => Mathf.FloorToInt((Mathf.Min(0f, end) - margin) / size);
                int To(float end) => Mathf.CeilToInt((Mathf.Max(0f, end) + margin) / size);
                for (int i = From(way.x); i < To(way.x); i++)
                    for (int k = From(way.z); k < To(way.z); k++)
                    {
                        if (there != null && !there((i + 0.5f) * size, (k + 0.5f) * size)) continue;
                        Vector3 At(int a, int c) => new Vector3(a * size, h(a * size, c * size), c * size);
                        t.Add(At(i, k)); t.Add(At(i + 1, k)); t.Add(At(i + 1, k + 1));
                        t.Add(At(i, k)); t.Add(At(i + 1, k + 1)); t.Add(At(i, k + 1));
                    }
                return t.ToArray();
            }
            var walkTris = Grid(Walk, cell);
            var drawnTris = bump > 0f ? Grid(Drawn, 2f) : drawnToo ? Grid(Walk, cell) : null;
            var owner = new object();
            var b = WeddingTrainBody();
            FFXU.Runtime.Rooms3D.WalkFloor.ResetForTest();
            FFXU.Runtime.Rooms3D.WalkFloor.SetBase(owner, walkTris, walkTris.Length);
            var drawn = drawnTris != null ? FFXU.Runtime.Rooms3D.FloorTris.Of(drawnTris) : null;
            if (drawn != null) FFXU.Runtime.Rooms3D.WalkFloor.SetDrawn(owner, drawn);
            float FloorAt(Vector3 p)
            {
                // past a drawn floor's edge there is nothing (past the walk mesh alone the ground goes on)
                if (drawnToo && there != null && !there((Mathf.Floor(p.x / cell) + 0.5f) * cell, (Mathf.Floor(p.z / cell) + 0.5f) * cell))
                    return float.NegativeInfinity;
                float h = Walk(p.x, p.z);
                if (drawn == null) return h;
                Vector3[]? arr = null;
                int hit = -1;
                drawn.Highest(p, p.y + 5f, ref h, ref arr, ref hit);
                return h;
            }
            try
            {
                var skin = new List<(Vector3 P, string A, float WA, string B)>();
                var drv = WeddingTrainDriver(b, out var J, skin);
                // the drawn vertices: each bone's matrix is read once an update, not once for each vertex on it
                var bones = new List<(Transform T, Matrix4x4 Bind)>();
                var boneOf = new Dictionary<string, int>();
                int Bone(string name)
                {
                    if (boneOf.TryGetValue(name, out int at)) return at;
                    bones.Add((b.ByName[name], b.ByName[name].worldToLocalMatrix * b.Root.transform.localToWorldMatrix));
                    return boneOf[name] = bones.Count - 1;
                }
                var verts = skin.ConvertAll(v => (v.P, v.WA, A: Bone(v.A), B: Bone(v.B), Name: v.A));
                var pose = new Matrix4x4[bones.Count];
                int panels = J.GetLength(0), joints = J.GetLength(1);
                var root = b.Root.transform;
                float dt = speed / 60f;
                const float turnS = 0.4f;
                float tStop = stand + (walk > 0f ? 1.5f : 0f), tTurn = tStop + (walk > 0f ? rest : 2.5f);
                float tEnd = until == Until.Stop ? tTurn : tTurn + turnS + lastS;
                int frames = Mathf.RoundToInt(tEnd / dt);
                Vector3 pos = Vector3.zero;
                var r = new SlopeMotion { WalkBehind = float.PositiveInfinity, WalkFront = float.NegativeInfinity,
                    Under = float.NegativeInfinity, UnderTurn = float.NegativeInfinity, UnderAt = "" };
                var creepFrom = new Vector3[panels, joints];
                var last = new Vector3[panels, joints];
                var lastD = new Vector3[panels, joints];
                var joint = new Vector3[panels, joints];
                bool creep = false;
                var csv = trace != null ? new System.Text.StringBuilder("t,rx,ry,rz,yaw,p,j,x,y,z,floor\n") : null;
                void Place(float yaw)
                {
                    root.rotation = Quaternion.Euler(0f, yaw, 0f);
                    // her feet are where the game puts them: on the walk mesh, or on the drawn floor over it
                    root.position = new Vector3(pos.x, FloorAt(new Vector3(pos.x, Walk(pos.x, pos.z), pos.z)), pos.z);
                }
                Place(yaw0);
                drv.Tick(null, 0, dt, 1f, cut: true, null, root);
                for (int f = 1; f <= frames; f++)
                {
                    float t = f * dt;
                    float v = t <= stand || t >= tStop + 0.15f ? 0f
                        : t < tStop ? walk * Mathf.Clamp01((t - stand) / 0.25f) : walk * (1f - (t - tStop) / 0.15f);
                    float yaw = yaw0 + 180f * Mathf.Clamp01((t - tTurn) / turnS);
                    Place(yaw);
                    pos += root.rotation * Vector3.back * (v * dt * Mathf.Cos(deg * Mathf.Deg2Rad));
                    Place(yaw);
                    drv.Tick(null, 0, dt, 1f, cut: false, null, root);
                    float mean = 0f, front = float.NegativeInfinity, down = 0f, over = float.NegativeInfinity;
                    int n = 0;
                    bool walking = t > stand + 0.5f && t <= tStop;
                    for (int p = 0; p < panels; p++)
                        for (int j = 0; j < joints; j++) joint[p, j] = J[p, j].position;
                    for (int p = 0; p < panels; p++)
                        for (int j = 1; j < joints; j++)
                        {
                            Vector3 w = joint[p, j];
                            Vector3 q = root.InverseTransformPoint(w);
                            if (csv != null && (f % (6 / speed) == 0 || (t > tTurn - 0.25f && t <= tTurn)))
                                csv.Append(FormattableString.Invariant($"{t:F3},{root.position.x:F3},{root.position.y:F3},{root.position.z:F3},{yaw:F1},{p},{j},{w.x:F3},{w.y:F3},{w.z:F3},{FloorAt(w):F3}\n"));
                            if (j >= joints - 3)
                            {
                                mean += q.z; n++;
                                down += -(w.z - root.position.z);
                                front = Mathf.Max(front, -q.z);
                                // square to the floor: straight up, one height is more over a steeper floor
                                float h = FloorAt(w), hx = FloorAt(w + Vector3.right * 0.1f) - h, hz = FloorAt(w + Vector3.forward * 0.1f) - h;
                                if (float.IsFinite(h + hx + hz)) over = Mathf.Max(over, (w.y - h) / Mathf.Sqrt(1f + 100f * (hx * hx + hz * hz)));
                            }
                            r.Path = Fold(Fold(Fold(r.Path, w.x), w.y), w.z);
                            Vector3 dq = q - last[p, j];
                            if (walking && Vector3.Dot(dq, lastD[p, j]) < 0f)
                                r.WalkBack = Mathf.Max(r.WalkBack, Mathf.Min(dq.magnitude, lastD[p, j].magnitude));
                            if (t > tTurn - 1.5f && t <= tTurn && Vector3.Dot(dq, lastD[p, j]) < 0f)
                                r.Twitch = Mathf.Max(r.Twitch, Mathf.Min(dq.magnitude, lastD[p, j].magnitude));
                            lastD[p, j] = dq;
                            last[p, j] = q;
                            if (t < 1f) continue;
                            float len = (WeddingTrain[p][j] - WeddingTrain[p][j - 1]).magnitude;
                            r.LinkMax = Mathf.Max(r.LinkMax, (w - joint[p, j - 1]).magnitude / len - 1f);
                            if (p + 1 < panels)
                                r.SeamMax = Mathf.Max(r.SeamMax, (joint[p + 1, j] - w).magnitude
                                    / (WeddingTrain[p + 1][j] - WeddingTrain[p][j]).magnitude - 1f);
                            if (t <= tTurn) r.SeamWalk = r.SeamMax;
                        }
                    mean /= n;
                    down /= n;
                    if (t <= stand) { r.CutBehind = mean; r.CutFront = front; }
                    else if (walking) { r.WalkBehind = Mathf.Min(r.WalkBehind, mean); r.WalkFront = Mathf.Max(r.WalkFront, front); }
                    else if (t > tStop && t <= tTurn) { r.StopBehind = mean; r.StopFront = front; r.StopDownhill = down; }
                    else if (t > tTurn) { r.TurnBehind = mean; r.TurnFront = front; }
                    if (f == Mathf.RoundToInt(tTurn / dt))
                        for (int p = 0; p < panels; p++)
                        {
                            Vector3 w = joint[p, joints - 1];
                            r.TipOver = Mathf.Max(r.TipOver, w.y - Walk(w.x, w.z));
                        }
                    if (f == Mathf.RoundToInt(stand / dt) || f == Mathf.RoundToInt(tTurn / dt)) r.Over = Mathf.Max(r.Over, over);
                    if (walking) r.WalkOver = Mathf.Max(r.WalkOver, over);
                    if (t > tTurn - 1.5f && t <= tTurn)
                    {
                        for (int p = 0; p < panels; p++)
                            for (int j = 1; j < joints; j++)
                                if (!creep) creepFrom[p, j] = joint[p, j];
                                else r.Creep = Mathf.Max(r.Creep, (joint[p, j] - creepFrom[p, j]).magnitude);
                        creep = true;
                    }
                    if (t < 1f) continue;
                    for (int i = 0; i < pose.Length; i++) pose[i] = bones[i].T.localToWorldMatrix * bones[i].Bind;
                    for (int i = 0; i < verts.Count; i++)
                    {
                        var (sp, wa, va, vb, a) = verts[i];
                        Vector3 q = wa * pose[va].MultiplyPoint3x4(sp) + (1f - wa) * pose[vb].MultiplyPoint3x4(sp);
                        float under = FloorAt(q) - q.y;
                        if (t > tTurn) r.UnderTurn = Mathf.Max(r.UnderTurn, under);
                        else if (under > r.Under) { r.Under = under; r.UnderAt = FormattableString.Invariant($"{a} at {t:F2} s"); }
                    }
                    if (seen != null && seen(r)) break;
                }
                if (csv != null) System.IO.File.WriteAllText(trace!, csv.ToString());
                return r;
            }
            finally
            {
                FFXU.Runtime.Rooms3D.WalkFloor.ResetForTest();
                UnityEngine.Object.DestroyImmediate(b.Root);
            }
        }

        /// <summary>The fault of a train without the slope rules: standing, it lies in front of her.</summary>
        private static bool InFront(SlopeMotion m) => m.StopBehind < 0f;

        /// <summary>How high the lying joints are over a level floor, the same in every test that asks: worked out once.</summary>
        private static float LevelOver => _levelOver ??= SlopeTrain(0f, Facing.Downhill, 0f, until: Until.Stop).Over;
        private static float? _levelOver;

        private static ulong Fold(ulong h, float v) => (h ^ (uint)BitConverter.SingleToInt32Bits(v)) * 1099511628211UL + 1UL;

        private static string Describe(SlopeMotion m) => FormattableString.Invariant(
            $"behind cut {m.CutBehind:F1} walk {m.WalkBehind:F1} stop {m.StopBehind:F1} turned {m.TurnBehind:F1}; most in front {m.CutFront:F1}/{m.WalkFront:F1}/{m.StopFront:F1}/{m.TurnFront:F1}; downhill {m.StopDownhill:F1}; creep {m.Creep:F3} twitch {m.Twitch:F3}; under {m.Under:F3} ({m.UnderAt}), turning {m.UnderTurn:F3}; links +{m.LinkMax:P1}, seams +{m.SeamMax:P1}; walk there-and-back {m.WalkBack:F3}; over the floor {m.Over:F2}, walking {m.WalkOver:F2}, hem {m.TipOver:F2}");

        /// <summary>Lane B616: the train on a slope as it was, for the "before" side of these tests. Dispose restores.</summary>
        private readonly struct SlopeOff : IDisposable
        {
            private readonly bool _was;
            private SlopeOff(bool was) => _was = was;
            public static SlopeOff Begin()
            {
                var off = new SlopeOff(ClothChainDriver.SlopeFloor);
                ClothChainDriver.SlopeFloor = false;
                return off;
            }
            public void Dispose() => ClothChainDriver.SlopeFloor = _was;
        }

        /// <summary>Lane B616: what holds on any slope: the train lies behind her while she stands, walks, has stopped and
        /// has turned round, and none of its lying part is in front of her feet.</summary>
        private static void BehindHer(List<string> fails, string what, SlopeMotion m, Until until = Until.Turned)
        {
            // on the level the lying joints' mean is 12 behind her
            void Least(string when, float behind) { if (!(behind >= 7f)) fails.Add($"{what}: {when} the train lies {behind:F1} behind her"); }
            void Front(string when, float front) { if (!(front <= 0f)) fails.Add($"{what}: {when} the train reaches {front:F1} in front of her"); }
            Least("standing", m.CutBehind); Least("walking", m.WalkBehind); Least("stopped", m.StopBehind);
            Front("standing", m.CutFront); Front("walking", m.WalkFront); Front("stopped", m.StopFront);
            if (until == Until.Turned) { Least("turned", m.TurnBehind); Front("turned", m.TurnFront); }
        }

        [TestCase(10f, 1)]
        [TestCase(35f, 1)]
        [TestCase(20f, 2)]
        public void ATrainStaysBehindHerOnASlope(float deg, int speed)
        {
            // Lane B616 (owner, omeg00: "when facing looking downhill ... the train will like slide down in front of her"). A
            // lying link was pulled straight down, so along a slope it was pulled downhill, whichever way she faced.
            // Rule: on a slope of 10 to 35 degrees, facing down it, up it or across it, the train lies behind her as on the
            // level, and once she stands it stays where it lies.
            if (speed == 1)
            {
                using var off = SlopeOff.Begin();
                var was = SlopeTrain(deg, Facing.Downhill, 0f, until: Until.Stop, seen: InFront);
                TestContext.WriteLine($"{deg} degrees downhill x{speed}, before: {Describe(was)}");
                Assert.Less(was.StopBehind, 0f, "without the slope rules the train slides down in front of her (the case lost its fault)");
            }
            var fails = new List<string>();
            // on an even slope the walk's speed changes nothing that is measured here (15 and 60 were within 0.4): the fast
            // one, and the slow one on uneven ground (ATrainLiesOnUnevenGround, which also has 10 degrees across). The ends
            // of the range at x1 and its middle at x2, whose longer step is what differs; she turns round at 35 and 20.
            const float walk = 60f;
            Until until = deg == 10f ? Until.Stop : Until.Turned;
            foreach (Facing facing in deg == 10f
                         ? new[] { Facing.Downhill, Facing.Uphill } : new[] { Facing.Downhill, Facing.Uphill, Facing.Across })
            {
                var m = SlopeTrain(deg, facing, walk, speed, until: until);
                string what = $"{deg} degrees {facing} walk {walk}";
                TestContext.WriteLine($"{what} x{speed}: {Describe(m)}");
                BehindHer(fails, what, m, until);
                if (facing == Facing.Across && Mathf.Abs(m.StopDownhill) > 4f) fails.Add($"{what}: the train lies {m.StopDownhill:F1} to her downhill side");
                if (m.Creep > 0.3f) fails.Add($"{what}: the resting train creeps {m.Creep:F2} in a second and a half");
                if (m.Twitch > 0.02f) fails.Add($"{what}: the resting train twitches {m.Twitch:F3}");
                if (m.Under > 0.02f) fails.Add($"{what}: the train is {m.Under:F2} under the slope ({m.UnderAt})");
                if (m.WalkBack > 0.05f) fails.Add($"{what}: walking, a joint jumps {m.WalkBack:F2} and comes back");
                if (m.SeamWalk > 0.2f) fails.Add($"{what}: a seam is {m.SeamWalk:P0} wider than authored");
            }
            Assert.IsEmpty(fails, string.Join("; ", fails));
        }

        [TestCase(0f)]
        [TestCase(10f)]
        [TestCase(20f)]
        public void ATrainLiesOnUnevenGround(float deg)
        {
            // Lane B616 (owner: "it clips and acts weirdly on sloped terrain"): on ground that rises and falls (0.8 over a few
            // units) a tip in a dip was refused its floor when the floor's plane passed over the joint above, and sank up to
            // 6 units through it. Rule: standing and walking the train lies on the drawn ground, behind her and in
            // one sheet, and once it lies it lies still.
            using (SlopeOff.Begin())
            {
                var was = SlopeTrain(deg, Facing.Downhill, deg == 0f ? 30f : 0f, 1, 0.4f, until: Until.Stop,
                    seen: m => m.Under > 1f || InFront(m));
                TestContext.WriteLine($"{deg} degrees uneven, before: {Describe(was)}");
                Assert.IsTrue(was.Under > 1f || was.StopBehind < 0f,
                    "without the slope rules the train sinks through uneven ground or slides in front (the case lost its fault)");
            }
            var fails = new List<string>();
            // the slow walk is the harder one on bumps; the fast one is kept where it was the worse (down 10 degrees, level
            // across). On the level, "up" is "down" again: these bumps are the same turned half round. She turns round on
            // the level, and at 20 degrees from facing down it.
            foreach (var (facing, walk) in deg == 0f ? new[] { (Facing.Downhill, 15f), (Facing.Across, 60f) }
                         : deg == 10f ? new[] { (Facing.Downhill, 60f), (Facing.Across, 15f) }
                         : new[] { (Facing.Downhill, 15f), (Facing.Uphill, 15f), (Facing.Across, 15f) })
            {
                Until until = deg == 0f || (deg == 20f && facing == Facing.Downhill) ? Until.Turned : Until.Stop;
                string what = $"{deg} degrees {facing} walk {walk} uneven";
                string? dir = Environment.GetEnvironmentVariable("FFXU_CHAIN_TRACE_DIR");
                var m = SlopeTrain(deg, facing, walk, 1, 0.4f,
                    dir != null ? System.IO.Path.Combine(dir, $"slope-{deg:F0}-{facing}-v{walk:F0}-b0.4.csv") : null, until: until);
                TestContext.WriteLine($"{what}: {Describe(m)}");
                if (m.StopBehind < 7f || m.WalkBehind < 7f || m.CutBehind < 7f) fails.Add($"{what}: the train lies {m.CutBehind:F1}/{m.WalkBehind:F1}/{m.StopBehind:F1} behind her");
                // Turned half round on the spot the train does not always come all the way round until she walks: its
                // middle panel can stay hooked forward past her legs. A known limit, older than B616 (on level floor it
                // ends in front of her in 10 of 24 such turns, with these rules and without): held here at what it is.
                if (until == Until.Turned && m.TurnBehind < 5f) fails.Add($"{what}: after she turned round the train lies {m.TurnBehind:F1} behind her");
                // over bumps a dragged joint goes up and down with the ground; far from the 1.5 to 4.5 it jumped before
                if (m.WalkBack > 0.8f) fails.Add($"{what}: walking, a joint jumps {m.WalkBack:F2} and comes back");
                if (m.SeamWalk > 0.2f) fails.Add($"{what}: a seam is {m.SeamWalk:P0} wider than authored");
                if (m.Under > 0.3f) fails.Add($"{what}: the train is {m.Under:F2} under the ground ({m.UnderAt})");
                if (m.Twitch > 0.05f) fails.Add($"{what}: the resting train twitches {m.Twitch:F3}");
            }
            Assert.IsEmpty(fails, string.Join("; ", fails));
        }

        [Test]
        public void ALevelFloorsTrainIsNotTouchedByTheSlopeRules()
        {
            // Lane B616: B594's train on a level floor is as it was, to the last bit.
            SlopeMotion was;
            using (SlopeOff.Begin()) was = SlopeTrain(0f, Facing.Downhill, 30f, rest: 2.5f);
            var now = SlopeTrain(0f, Facing.Downhill, 30f, rest: 2.5f);
            Assert.AreEqual(Describe(was), Describe(now));
            Assert.AreEqual(was.Path, now.Path, "every joint is where it was, to the last bit");
        }

        [Test]
        public void ATrainOnLevelFloorBesideASlopeIsNotTouched()
        {
            // Lane B616 (live hiku19: stairs near the level deck switched the slope rules on for the whole train, which then
            // moved more lying still, and cost 1.2 ms). Rule: the slope rules are a link's own. A ramp 24 units to each side
            // of her, well within the cloth's reach, changes nothing for a train that lies on level floor.
            SlopeMotion was;
            float Ramps(float x, float z) => Mathf.Max(0f, Mathf.Abs(x) - 24f) * 0.5f;
            // the longer stands: on the level, whether the train comes round behind her after the turn hangs on when she
            // turns (ATrainLiesOnUnevenGround), and with these it does
            using (SlopeOff.Begin()) was = SlopeTrain(0f, Facing.Downhill, 15f, 1, 0f, null, Ramps, stand: 3f, lastS: 4f);
            var now = SlopeTrain(0f, Facing.Downhill, 15f, 1, 0f, null, Ramps, stand: 3f, lastS: 4f);
            TestContext.WriteLine($"without the slope rules: {Describe(was)}");
            TestContext.WriteLine($"with them: {Describe(now)}");
            Assert.Greater(now.TurnBehind, 7f, "static contact must not arrest a half-turn in front of the legs");
            Assert.AreEqual(Describe(was), Describe(now));
            Assert.AreEqual(was.Path, now.Path, "every joint is where it was, to the last bit");
        }

        [Test]
        public void ATrainLiesOnABrokenSlope()
        {
            // Lane B616 review: (1) up a slope steeper than 27 degrees the footprint's uphill end found no floor, and the
            // plane under her feet stood in for it: past a break to a gentler slope that lifted the tip half a unit off the
            // floor. (2) A stepped ramp, level treads and slopes in turn (it never showed a fault). Rule: a resting joint is
            // as high over its floor as on an even one.
            float level = LevelOver;
            float t35 = Mathf.Tan(35f * Mathf.Deg2Rad), t30 = Mathf.Tan(30f * Mathf.Deg2Rad);
            float Break(float x, float z) => z < 4f ? z * t35 : 4f * t35 + (z - 4f) * t30;
            // treads of 8 units, each 0.8 over the last, with a ramp of 4 units between them
            float Steps(float x, float z)
            {
                float at = Mathf.Floor(z / 12f), on = z - at * 12f;
                return 0.8f * (at + Mathf.Clamp01((on - 8f) / 4f));
            }
            var fails = new List<string>();
            foreach (var (what, shape, walk) in new (string, Func<float, float, float>, float)[]
                { ("35 to 30 degrees", Break, 0f), ("stepped ramp", Steps, 15f) })
            {
                var m = SlopeTrain(0f, Facing.Downhill, walk, 1, 0f, null, shape, until: Until.Stop);
                TestContext.WriteLine($"{what}: {Describe(m)} (level {level:F2})");
                if (m.Over > level + 0.15f) fails.Add($"{what}: a resting joint is {m.Over:F2} over the floor, on the level {level:F2}");
                if (m.StopBehind < 7f) fails.Add($"{what}: the train lies {m.StopBehind:F1} behind her");
                if (m.Under > 0.05f) fails.Add($"{what}: the train is {m.Under:F2} under the floor ({m.UnderAt})");
            }
            Assert.IsEmpty(fails, string.Join("; ", fails));
        }

        [TestCase(10f)]
        [TestCase(20f)]
        public void ATrainPastTheWalkMeshOnASlopeStaysBehindHer(float deg)
        {
            // Lane B616: in a painted room the walk mesh is the only floor and ends close by her; the plane under her feet
            // stands in for the ground past it. A link lying there had no slope under it, and was pulled down that plane.
            // Rule: past the walk mesh's edge the train lies on the slope as on it.
            SlopeMotion was;
            using (SlopeOff.Begin()) was = SlopeTrain(deg, Facing.Downhill, 0f, 1, 0f, null, null, (x, z) => z < 4f, until: Until.Stop, seen: InFront);
            var m = SlopeTrain(deg, Facing.Downhill, 0f, 1, 0f, null, null, (x, z) => z < 4f);
            TestContext.WriteLine($"{deg} degrees, mesh ends 4 behind her, before: {Describe(was)}");
            TestContext.WriteLine($"{deg} degrees, mesh ends 4 behind her: {Describe(m)}");
            Assert.Less(was.StopBehind, 0f, "without the slope rules the train slides down in front of her (the case lost its fault)");
            var fails = new List<string>();
            BehindHer(fails, $"{deg} degrees past the mesh", m);
            if (m.Under > 0.05f) fails.Add($"the train is {m.Under:F2} under the ground ({m.UnderAt})");
            if (m.Twitch > 0.02f) fails.Add($"the resting train twitches {m.Twitch:F3}");
            Assert.IsEmpty(fails, string.Join("; ", fails));
        }

        [TestCase(1f)]
        [TestCase(0.5f)]
        public void ATrainStaysBehindHerOnAFinelyMeshedSlope(float cell)
        {
            // Lane B616 review: a floor that slopes for less than 1.25 units is taken for a plate's bevel, one triangle at a
            // time; a hill in triangles smaller than that was all bevels, and the train slid down in front of her on it.
            // Rule: what counts is how far the slope goes on, not how it is cut up.
            // The floor goes on 24 units round her way, as far as the longest panel reaches lying out straight: every tick
            // reads every triangle near her, and half-unit squares out to 49 units took 6 s a run.
            SlopeMotion was;
            using (SlopeOff.Begin()) was = SlopeTrain(20f, Facing.Downhill, 0f, cell: cell, until: Until.Stop, margin: 24f, seen: InFront);
            var m = SlopeTrain(20f, Facing.Downhill, 5f, cell: cell, until: Until.Stop, margin: 24f, rest: 2.5f);
            TestContext.WriteLine($"20 degrees in {cell} squares, before: {Describe(was)}");
            TestContext.WriteLine($"20 degrees in {cell} squares: {Describe(m)}");
            Assert.Less(was.StopBehind, 0f, "without the slope rules the train slides down in front of her (the case lost its fault)");
            var fails = new List<string>();
            BehindHer(fails, $"20 degrees in {cell} squares", m, Until.Stop);
            if (m.Twitch > 0.02f) fails.Add($"the resting train twitches {m.Twitch:F3}");
            if (m.Under > 0.02f) fails.Add($"the train is {m.Under:F2} under the slope ({m.UnderAt})");
            Assert.IsEmpty(fails, string.Join("; ", fails));
        }

        [TestCase(8f)]
        [TestCase(12f)]
        [TestCase(16f)]
        public void ATrainOnALandingAboveARampLiesStill(float end)
        {
            // Lane B616 review: she stands on a ramp and the train lies on the level landing above it. Past the landing's far
            // end there is no floor, and the ramp's plane under her feet, carried there, passes far over the landing: as
            // the footprint's floor it threw the hem up, and refused altogether the hem fell off the edge and was put back.
            // Rule: past the edge the landing goes on, as level ground does past its own edge.
            float t20 = Mathf.Tan(20f * Mathf.Deg2Rad);
            float level = LevelOver;
            string? dir = Environment.GetEnvironmentVariable("FFXU_CHAIN_TRACE_DIR");
            var m = SlopeTrain(0f, Facing.Downhill, 0f, 1, 0f, dir != null ? System.IO.Path.Combine(dir, $"landing-{end:F0}.csv") : null,
                (x, z) => Mathf.Min(z, 4f) * t20, (x, z) => z < end, drawnToo: true, until: Until.Stop);
            TestContext.WriteLine($"landing to {end}: {Describe(m)} (level {level:F2})");
            var fails = new List<string>();
            if (m.Twitch > 0.05f) fails.Add($"a joint goes {m.Twitch:F2} to and fro");
            if (m.Creep > 0.3f) fails.Add($"a joint moves {m.Creep:F2} in a second and a half");
            if (m.StopBehind < 7f) fails.Add($"the train lies {m.StopBehind:F1} behind her");
            if (m.Over > level + 0.15f) fails.Add($"a resting joint is {m.Over:F2} over the landing, on the level {level:F2}");
            if (m.TipOver > level + 0.15f) fails.Add($"a hem joint past the landing is {m.TipOver:F2} over it");
            if (m.Under > 0.05f) fails.Add($"the train is {m.Under:F2} under the landing ({m.UnderAt})");
            Assert.IsEmpty(fails, string.Join("; ", fails));
        }

        [TestCase(12f)]
        [TestCase(21f)]
        [TestCase(34f)]
        public void ATrainOverTheEdgeOfASlopeLiesStill(float deg)
        {
            // Lane B616 (live hiku19, the platform's edge over the hull: a tip over nothing jumped 1 to 3 units up onto the
            // plane under her feet and fell off it again). The floor rule let that plane stand in for the missing floor and
            // the slope rules did not. Rule: past a slope's edge both take the same floor, and the train lies still.
            var fails = new List<string>();
            foreach (float edge in new[] { -4f, -8f, -12f })
            {
                var m = SlopeTrain(deg, Facing.Uphill, 0f, 1, 0f, null, null, (x, z) => z > edge, drawnToo: true, until: Until.Stop);
                TestContext.WriteLine($"{deg} degrees, edge {edge}: {Describe(m)}");
                if (m.Twitch > 0.05f) fails.Add($"edge {edge}: a joint goes {m.Twitch:F2} to and fro");
                if (m.Creep > 0.5f) fails.Add($"edge {edge}: a joint moves {m.Creep:F2} in a second and a half");
            }
            Assert.IsEmpty(fails, string.Join("; ", fails));
        }

        /// <summary>What <see cref="StairsTrain"/> measured from half a second after she stopped to the end of the
        /// stand.</summary>
        internal struct StairsMotion
        {
            /// <summary>Times a train joint went more than half a unit up or down in one update and as far back in the
            /// next.</summary>
            public int Flips;
            /// <summary>The largest such there-and-back, and the most a joint went up in one update.</summary>
            public float Back, Up;
            /// <summary>The mean place behind her of the panels' last joints at the end.</summary>
            public float Behind;
        }

        /// <summary>
        /// Lane B616 fix 1: she runs down a flight of stairs for 1.5 s, stops on the level landing at its foot and
        /// stands 2.5 s, the train up the stairs behind her. The stairs are made up, as rooms build them: drawn treads
        /// <paramref name="tread"/> deep, each <paramref name="rise"/> over the last, and one walk mesh ramp through
        /// them, <paramref name="half"/> units to each side of her and open past it (an edge). The run is
        /// <paramref name="yaw"/> degrees off the stairs' line. <paramref name="untilFault"/> ends it, half a
        /// second after the stop or later, at the first there-and-back or when the train does not lie behind her.
        /// </summary>
        internal static StairsMotion StairsTrain(float hz, float yaw, float first, float tread, float rise, float half, bool untilFault = false)
        {
            var b = WeddingTrainBody();
            var owner = new object();
            var walkTris = new List<Vector3>();
            var drawnTris = new List<Vector3>();
            void Quad(List<Vector3> to, float x0, float x1, float z0, float y0, float z1, float y1)
            {
                Vector3 p = new Vector3(x0, y0, z0), q = new Vector3(x1, y0, z0), u = new Vector3(x1, y1, z1), v = new Vector3(x0, y1, z1);
                to.Add(p); to.Add(u); to.Add(q);
                to.Add(p); to.Add(v); to.Add(u);
            }
            // she faces -z: the landing goes on before her, the stairs climb behind her from `first`
            const int steps = 40;
            Quad(walkTris, -40f, 40f, -80f, 0f, first, 0f);
            // the ramp comes out over the front of each tread and goes under its back, as hiku19's does
            Quad(walkTris, -half * 0.5f, half * 0.5f, first - 0.5f * tread, 0f, first + (steps - 0.5f) * tread, steps * rise);
            Quad(drawnTris, -40f, 40f, -80f, 0f, first, 0f);
            for (int i = 0; i < steps; i++)
                Quad(drawnTris, -half, half, first + i * tread, (i + 1) * rise, first + (i + 1) * tread, (i + 1) * rise);
            FFXU.Runtime.Rooms3D.WalkFloor.ResetForTest();
            FFXU.Runtime.Rooms3D.WalkFloor.SetBase(owner, walkTris.ToArray(), walkTris.Count);
            FFXU.Runtime.Rooms3D.WalkFloor.SetDrawn(owner, FFXU.Runtime.Rooms3D.FloorTris.Of(drawnTris.ToArray()));
            try
            {
                var drv = WeddingTrainDriver(b, out var J);
                int panels = J.GetLength(0), joints = J.GetLength(1);
                var root = b.Root.transform;
                Quaternion face = Quaternion.Euler(0f, yaw, 0f);
                float dt = 1f / hz;
                const float run = 1.5f, stand = 2.5f, speed = 60f;
                var last = new float[panels, joints];
                var lastD = new float[panels, joints];
                var r = new StairsMotion();
                // down the walk mesh's ramp, as the game moves her
                void Place(float t)
                {
                    float bob = t < run ? 0.35f * Mathf.Abs(Mathf.Sin(10f * t)) : 0.05f * Mathf.Sin(3.8f * t);
                    Vector3 at = face * new Vector3(0f, 0f, Mathf.Max(0f, run - t) * speed);
                    at.y = bob + Mathf.Clamp((at.z - first + 0.5f * tread) / tread, 0f, steps) * rise;
                    root.SetPositionAndRotation(at, face);
                }
                Place(0f);
                drv.Tick(null, 0, dt, 1f, cut: true, null, root);
                int frames = Mathf.RoundToInt((run + stand) / dt);
                for (int f = 1; f <= frames; f++)
                {
                    float t = f * dt;
                    Place(t);
                    drv.Tick(null, 0, dt, 1f, cut: false, null, root);
                    float behind = 0f;
                    for (int p = 0; p < panels; p++)
                    {
                        for (int j = 1; j < joints; j++)
                        {
                            float y = J[p, j].position.y - root.position.y, d = y - last[p, j];
                            if (t > run + 0.5f)
                            {
                                if (d * lastD[p, j] < 0f)
                                {
                                    float back = Mathf.Min(Mathf.Abs(d), Mathf.Abs(lastD[p, j]));
                                    if (back > 0.5f) r.Flips++;
                                    r.Back = Mathf.Max(r.Back, back);
                                }
                                r.Up = Mathf.Max(r.Up, d);
                            }
                            last[p, j] = y;
                            lastD[p, j] = d;
                        }
                        behind += root.InverseTransformPoint(J[p, joints - 1].position).z / panels;
                    }
                    r.Behind = behind;
                    if (untilFault && t > run + 0.5f && (r.Flips > 0 || behind < 7f)) break;
                }
                return r;
            }
            finally
            {
                FFXU.Runtime.Rooms3D.WalkFloor.ResetForTest();
                UnityEngine.Object.DestroyImmediate(b.Root);
            }
        }

        [TestCase(160f, 0f, 2f, 2.5f, 2f, 5f)]
        [TestCase(160f, 12f, 2f, 2.5f, 2f, 9f)]
        [TestCase(160f, 12f, 4f, 2.5f, 2f, 5f)]
        [TestCase(160f, 12f, 2f, 3f, 1.2f, 5f)]
        [TestCase(60f, 12f, 2f, 2.5f, 2f, 5f)]
        [TestCase(60f, 0f, 4f, 4f, 2f, 9f)]
        public void ATrainOnStairsBehindHerLiesStill(float hz, float yaw, float first, float tread, float rise, float half)
        {
            // Lane B616 fix 1 (review M1; live hiku19, a platform with stairs behind it): she stands on level floor and
            // the train lies up the stairs and over their side. The walk mesh's ramp and the treads were its floor in
            // turn, and joints went up and down by up to 2 to 10 units every few updates while she stood (29 to 428
            // times from half a second after the stop in these cases, before this fix). The older slope tests stand her
            // on the slope and look 2.5 s after the stop, when the grip already holds the train. Rule: from half a
            // second after she stops no joint goes there and back, and the train lies behind her; without the slope
            // rules it falls down the stairs in front of her, or twitches.
            StairsMotion was;
            using (SlopeOff.Begin()) was = StairsTrain(hz, yaw, first, tread, rise, half, untilFault: true);
            var now = StairsTrain(hz, yaw, first, tread, rise, half);
            string Say(StairsMotion m) => FormattableString.Invariant($"{m.Flips} there-and-back, largest {m.Back:F2}, most up in an update {m.Up:F2}, {m.Behind:F1} behind her");
            TestContext.WriteLine($"without the slope rules: {Say(was)}");
            TestContext.WriteLine($"with them: {Say(now)}");
            Assert.IsTrue(was.Behind < 7f || was.Flips > 0, "without the slope rules the train falls down the stairs or twitches (the case lost its fault)");
            Assert.AreEqual(0, now.Flips, "joints go more than half a unit up or down and back: " + Say(now));
            Assert.Less(now.Back, 0.3f, "a joint goes to and fro");
            Assert.Less(now.Up, 1f, "a joint is thrown up in one update");
            Assert.Greater(now.Behind, 7f, "the train lies behind her");
        }

        /// <summary>She walks 3 s over a floor, by <paramref name="walk"/> units a second along -z from
        /// <paramref name="from"/>; <paramref name="each"/> gets each tick. Returns every joint's path in one
        /// number.</summary>
        private static ulong WalkOver(Vector3[] tris, float from, float walk, Func<float, float> height, Action<float, ClothChainDriver>? each)
        {
            var b = WeddingTrainBody();
            var owner = new object();
            FFXU.Runtime.Rooms3D.WalkFloor.ResetForTest();
            FFXU.Runtime.Rooms3D.WalkFloor.SetBase(owner, tris, tris.Length);
            try
            {
                var drv = WeddingTrainDriver(b, out var J);
                var root = b.Root.transform;
                ulong path = 0;
                for (int f = 0; f <= 180; f++)
                {
                    float z = from - walk * f / 60f;
                    root.position = new Vector3(0f, height(z), z);
                    drv.Tick(null, 0, 1f / 60f, 1f, cut: f == 0, null, root);
                    foreach (var j in J) path = Fold(Fold(Fold(path, j.position.x), j.position.y), j.position.z);
                    each?.Invoke(z, drv);
                }
                return path;
            }
            finally
            {
                FFXU.Runtime.Rooms3D.WalkFloor.ResetForTest();
                UnityEngine.Object.DestroyImmediate(b.Root);
            }
        }

        [Test]
        public void LinksHangingOverTheGroundAreNotSurveyed()
        {
            // Lane B616 fix 1 (review m2): waist-high links looked for a slope under them whenever they moved, though
            // none can reach the ground. Rule: they are skipped, and every joint goes where it went, to the last bit.
            float tan = Mathf.Tan(20f * Mathf.Deg2Rad);
            Vector3 P(float x, float z) => new Vector3(x, z * tan, z);
            var tris = new[] { P(-90f, -90f), P(90f, 90f), P(90f, -90f), P(-90f, -90f), P(-90f, 90f), P(90f, 90f) };
            int all = 0, some = 0;
            ulong was, now;
            ClothChainDriver.SkipHanging = false;
            try { was = WalkOver(tris, 20f, 15f, z => z * tan, (_, d) => all += d.LastSlopeSurveys); }
            finally { ClothChainDriver.SkipHanging = true; }
            now = WalkOver(tris, 20f, 15f, z => z * tan, (_, d) => some += d.LastSlopeSurveys);
            TestContext.WriteLine($"surveys while she walks: {all} for every link, {some} without those that hang free");
            Assert.AreEqual(was, now, "every joint is where it was, to the last bit");
            // she moves further than GroundStill each tick, so each link not skipped is surveyed at least once a tick
            Assert.GreaterOrEqual(all - some, 2 * WeddingTrain.Length * 180, "the two links at her waist of every panel are still surveyed");
        }

        [Test]
        public void ASlopesHoldEndsWithTheSlope()
        {
            // Lane B616 fix 1 (review m3): a link kept the last slope's hold when no slope was near any more, and was
            // pulled along it on the next one. Rule: once no slope is near, no link is held by one.
            float tan = Mathf.Tan(20f * Mathf.Deg2Rad);
            float Height(float z) => Mathf.Max(0f, z) * tan;
            Vector3 P(float x, float z) => new Vector3(x, Height(z), z);
            var tris = new[] { P(-90f, 0f), P(90f, 90f), P(90f, 0f), P(-90f, 0f), P(-90f, 90f), P(90f, 90f),
                P(-90f, -300f), P(90f, 0f), P(90f, -300f), P(-90f, -300f), P(-90f, 0f), P(90f, 0f) };
            int held = 0, left = -1;
            WalkOver(tris, 30f, 60f, Height, (z, d) => { if (z > 10f) held = Mathf.Max(held, d.SlopeHeldLinks); left = d.SlopeHeldLinks; });
            Assert.Greater(held, 0, "the slope holds the train while she walks on it");
            Assert.AreEqual(0, left, "150 units past the slope some link is still held by it");
        }

        [Test]
        public void ATrainOnASlopeAllocatesNothing()
        {
            var owner = new object();
            var b = WeddingTrainBody();
            float tan = Mathf.Tan(20f * Mathf.Deg2Rad);
            Vector3 P(float x, float z) => new Vector3(x, z * tan, z);
            var tris = new[] { P(-90f, -90f), P(90f, -90f), P(90f, 90f), P(-90f, -90f), P(90f, 90f), P(-90f, 90f) };
            FFXU.Runtime.Rooms3D.WalkFloor.ResetForTest();
            FFXU.Runtime.Rooms3D.WalkFloor.SetBase(owner, tris, tris.Length);
            FFXU.Runtime.Rooms3D.WalkFloor.SetDrawn(owner, FFXU.Runtime.Rooms3D.FloorTris.Of(tris));
            try
            {
                var drv = WeddingTrainDriver(b, out _);
                var root = b.Root.transform;
                drv.Tick(null, 0, 1f / 60f, 1f, cut: true, null, root);
                for (int f = 0; f < 240; f++) drv.Tick(null, 0, 1f / 60f, 1f, cut: false, null, root);
                Assert.IsTrue(drv.SheetHeld, "measure the settled sheet's anchor checks");
                long bytes = Allocations.LeastBytes(() =>
                {
                    long before = AllocCounter.TotalBytes();
                    for (int f = 0; f < 30; f++) drv.Tick(null, 0, 1f / 60f, 1f, cut: false, null, root);
                    return AllocCounter.Since(before);
                });
                Assert.LessOrEqual(bytes, 0L, "the train on a slope allocates");
            }
            finally
            {
                FFXU.Runtime.Rooms3D.WalkFloor.ResetForTest();
                UnityEngine.Object.DestroyImmediate(b.Root);
            }
        }
    }
}
