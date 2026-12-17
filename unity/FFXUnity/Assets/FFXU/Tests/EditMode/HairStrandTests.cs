// FFXU (lane B305, hanging-braids): the hanging chains for the rebuilt hair sheets (Rikku's braids, Yuna's tie,
// Kimahri's mane). Strand finding on synthetic sheets, and the solver: rest shape standing, gravity lying down and
// upside down, reset after a teleport, the floor, stability at 30-240 fps and x1-x8, no allocation per step.
#nullable enable
using System;
using System.Collections.Generic;
using FFXU.Runtime.Looks.Hair;
using FFXU.Runtime.Looks.ModelDetail;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests.EditMode
{
    public class HairStrandTests
    {
        private const int K = HairStrandSet.Nodes;

        // ------------------------------------------------------------------ strand finding

        /// <summary>A strip of quads from <paramref name="from"/> along <paramref name="along"/>, its first row (or both end rows) pinned.</summary>
        private static void Strip(List<Vector3> v, List<int> tris, List<bool> pins, Vector3 from, Vector3 along, int rows,
            bool pinBothEnds = false)
        {
            Vector3 side = Vector3.Cross(along.normalized, Vector3.forward).normalized * .1f;
            if (side.sqrMagnitude < 1e-6f) side = Vector3.right * .1f;
            int b = v.Count;
            for (int r = 0; r <= rows; r++)
            {
                Vector3 c = from + along * (r / (float)rows);
                v.Add(c - side); v.Add(c + side);
                bool pinned = r == 0 || pinBothEnds && r == rows;
                pins.Add(pinned); pins.Add(pinned);
            }
            for (int r = 0; r < rows; r++)
            {
                int a = b + r * 2;
                tris.AddRange(new[] { a, a + 1, a + 2, a + 1, a + 3, a + 2 });
            }
        }

        private static LoopSubdivider.SubdividedMeshData Mesh(List<Vector3> v, List<int[]> subs)
        {
            var uvs = new Vector4[]?[8];
            uvs[4] = new Vector4[v.Count];
            var skin = new BoneWeight[v.Count];
            for (int i = 0; i < skin.Length; i++) skin[i] = new BoneWeight { boneIndex0 = 0, weight0 = 1 };
            return new LoopSubdivider.SubdividedMeshData("strands", true, v.ToArray(), new Vector3[v.Count], null, null, skin,
                new[] { Matrix4x4.identity }, uvs, subs.ToArray(), Array.Empty<LoopSubdivider.BlendShapeData>(), default);
        }

        [Test]
        public void ABraidWithAFeatherOnItsTipIsOneStrandAndAStrapPinnedAtBothEndsIsNone()
        {
            var v = new List<Vector3>(); var pins = new List<bool>();
            var braid = new List<int>(); var feather = new List<int>(); var strap = new List<int>(); var loose = new List<int>();
            // Bind space: -Y is up, so a hanging braid runs along +Y.
            Strip(v, braid, pins, Vector3.zero, new Vector3(0, 3, 0), 6);
            // A pin-free feather .02 past the braid's tip (Rikku's c107 feathers hang so).
            int f0 = v.Count;
            v.Add(new Vector3(.1f, 3.02f, 0)); v.Add(new Vector3(.1f, 3.7f, 0)); v.Add(new Vector3(.05f, 3.3f, 0));
            pins.Add(false); pins.Add(false); pins.Add(false);
            feather.AddRange(new[] { f0, f0 + 1, f0 + 2 });
            // A strap pinned at both ends, and a pin-free card far away.
            Strip(v, strap, pins, new Vector3(3, 0, 0), new Vector3(0, 2, 0), 4, pinBothEnds: true);
            int l0 = v.Count;
            v.Add(new Vector3(-5, 0, 0)); v.Add(new Vector3(-5, 1, 0)); v.Add(new Vector3(-4.8f, 1, 0));
            pins.Add(false); pins.Add(false); pins.Add(false);
            loose.AddRange(new[] { l0, l0 + 1, l0 + 2 });
            var data = Mesh(v, new List<int[]> { braid.ToArray(), feather.ToArray(), strap.ToArray(), loose.ToArray() });

            var set = HairStrands.Solve(data, new[] { 0, 1, 2, 3 }, (sub, i) => pins[i], headRadius: .84f);

            Assert.IsNotNull(set);
            Assert.AreEqual(1, set!.Count, "the braid and its feather are one strand; the strap and the loose card are none");
            Assert.That(set.Length[0], Is.InRange(3.5f, 3.8f), "the strand runs from the pins through the feather");
            var uv4 = data.Uvs[4]!;
            foreach (int i in braid) Assert.AreEqual(1f, uv4[i].z, "braid vertex in strand 1");
            foreach (int i in feather) Assert.AreEqual(1f, uv4[i].z, "feather vertex in strand 1");
            foreach (int i in strap) Assert.AreEqual(0f, uv4[i].z, "strap vertex in no strand");
            foreach (int i in loose) Assert.AreEqual(0f, uv4[i].z, "loose card in no strand");
            Assert.AreEqual(0f, uv4[0].w, "pins at the root");
            Assert.AreEqual(1f, uv4[f0 + 1].w, 1e-4f, "the feather's far end is the tip");
            for (int r = 1; r <= 6; r++) Assert.Greater(uv4[r * 2].w, uv4[(r - 1) * 2].w, "arc fraction grows down the braid");
            // Rest nodes: root at the pins, then down the braid.
            Assert.AreEqual(0f, set.NodeBind[0].y, 1e-4f);
            for (int k = 1; k < K; k++) Assert.Greater(set.NodeBind[k].y, set.NodeBind[k - 1].y, "nodes run root to tip");
        }

        [Test]
        public void ALockAlongTheScalpIsNoStrandButABraidOffTheHeadIs()
        {
            // Head centre at the origin, radius .84; bind space -Y up. A lock pinned at the crown runs down the back of
            // the skull and ends at the nape, closer to the centre than its root (c007's top hair); a braid pinned at
            // the nape hangs down and back, away from the head (c107's braids).
            var v = new List<Vector3>(); var pins = new List<bool>();
            var scalp = new List<int>(); var braid = new List<int>();
            Strip(v, scalp, pins, new Vector3(0, -1.3f, .3f), new Vector3(0, 1.3f, .45f), 5);
            Strip(v, braid, pins, new Vector3(0, .3f, .75f), new Vector3(0, 2.4f, 1.6f), 6);
            var data = Mesh(v, new List<int[]> { scalp.ToArray(), braid.ToArray() });

            var set = HairStrands.Solve(data, new[] { 0, 1 }, (sub, i) => pins[i], .84f, Vector3.zero);

            Assert.IsNotNull(set);
            Assert.AreEqual(1, set!.Count, "only the braid hangs off the head");
            var uv4 = data.Uvs[4]!;
            foreach (int i in scalp) Assert.AreEqual(0f, uv4[i].z, "the scalp lock stays on B185's offsets");
            foreach (int i in braid) Assert.AreEqual(1f, uv4[i].z, "the braid is strand 1");
        }

        /// <summary>A strip of constant width along a polyline (first row pinned).</summary>
        private static void PolyStrip(List<Vector3> v, List<int> tris, List<bool> pins, params Vector3[] points)
        {
            Vector3 side = Vector3.right * .1f;
            int b = v.Count;
            for (int r = 0; r < points.Length; r++)
            {
                v.Add(points[r] - side); v.Add(points[r] + side);
                pins.Add(r == 0); pins.Add(r == 0);
            }
            for (int r = 0; r < points.Length - 1; r++)
            {
                int a = b + r * 2;
                tris.AddRange(new[] { a, a + 1, a + 2, a + 1, a + 3, a + 2 });
            }
        }

        [Test]
        public void ALockRootedOnTheCrownIsNoStrandEvenWhenItsTipHangsFarOut()
        {
            // c107's top lock: pinned on the crown (1.2 radii above the centre), it runs over the back of the skull
            // and ends below and well away from the head. Its tip passes every tip rule; its root does not.
            var v = new List<Vector3>(); var pins = new List<bool>();
            var crown = new List<int>(); var braid = new List<int>();
            Strip(v, crown, pins, new Vector3(.4f, -1f, .3f), new Vector3(0, 2.6f, 1.6f), 6);
            Strip(v, braid, pins, new Vector3(0, .3f, .75f), new Vector3(0, 2.4f, 1.6f), 6);
            var data = Mesh(v, new List<int[]> { crown.ToArray(), braid.ToArray() });

            var set = HairStrands.Solve(data, new[] { 0, 1 }, (sub, i) => pins[i], .84f, Vector3.zero);

            Assert.IsNotNull(set);
            Assert.AreEqual(1, set!.Count, "the crown lock stays on B185's offsets");
            var uv4 = data.Uvs[4]!;
            foreach (int i in crown) Assert.AreEqual(0f, uv4[i].z, "crown lock");
            foreach (int i in braid) Assert.AreEqual(1f, uv4[i].z, "braid");
        }

        [Test]
        public void ALockWhoseLastVertexDipsBelowTheCentreButWhoseTipLiesAboveIsNoStrand()
        {
            // A side lock lies out and up along the skull, then hooks down at its very end: its farthest vertex is
            // just below the head centre, but its last stretch as a whole lies above it (c107's side lock).
            var v = new List<Vector3>(); var pins = new List<bool>();
            var hook = new List<int>(); var braid = new List<int>();
            PolyStrip(v, hook, pins,
                new Vector3(.9f, .1f, .3f), new Vector3(1.3f, -.05f, .6f), new Vector3(1.7f, -.2f, .9f),
                new Vector3(2.1f, -.35f, 1.2f), new Vector3(2.5f, -.5f, 1.5f),
                new Vector3(2.5f, -.225f, 1.5f), new Vector3(2.5f, .05f, 1.5f));
            Strip(v, braid, pins, new Vector3(0, .3f, .75f), new Vector3(0, 2.4f, 1.6f), 6);
            var data = Mesh(v, new List<int[]> { hook.ToArray(), braid.ToArray() });

            var set = HairStrands.Solve(data, new[] { 0, 1 }, (sub, i) => pins[i], .84f, Vector3.zero);

            Assert.IsNotNull(set);
            Assert.AreEqual(1, set!.Count, "the hooked lock stays on B185's offsets");
            var uv4 = data.Uvs[4]!;
            foreach (int i in hook) Assert.AreEqual(0f, uv4[i].z, "hooked lock");
            foreach (int i in braid) Assert.AreEqual(1f, uv4[i].z, "braid");
        }

        [Test]
        public void SheetsWithoutPinsMakeNoStrands()
        {
            var v = new List<Vector3>(); var pins = new List<bool>(); var tris = new List<int>();
            Strip(v, tris, pins, Vector3.zero, new Vector3(0, 3, 0), 4);
            var data = Mesh(v, new List<int[]> { tris.ToArray() });
            Assert.IsNull(HairStrands.Solve(data, new[] { 0 }, (sub, i) => false, .84f));
        }

        // ------------------------------------------------------------------ the solver

        /// <summary>One straight strand of length 3 from <paramref name="root"/> along <paramref name="dir"/>.</summary>
        private static HairStrandState Strand(Vector3 root, Vector3 dir)
        {
            var st = new HairStrandState(1);
            Place(st, root, dir);
            return st;
        }

        private static void Place(HairStrandState st, Vector3 root, Vector3 dir)
        {
            for (int k = 0; k < K; k++) st.Rest[k] = root + dir.normalized * (3f * k / (K - 1));
        }

        private static readonly HairColliders None = new HairColliders(Vector3.zero, 0f, false, Vector3.zero, Vector3.zero, Vector3.zero, 0f);

        private static void Run(HairStrandState st, Vector3 authoredDown, float seconds, float fps, float speed = 1f,
            float floorY = float.NegativeInfinity)
        {
            float dt = speed / fps;
            int frames = Mathf.CeilToInt(seconds * fps);
            for (int i = 0; i < frames; i++) HairStrandSolver.Step(st, authoredDown, None, floorY, dt, snap: false);
        }

        [Test]
        public void StandingStillTheAuthoredShapeStays()
        {
            // A curved braid: authored down is world down (upright head), the shape bends forward.
            var st = new HairStrandState(1);
            for (int k = 0; k < K; k++) st.Rest[k] = new Vector3(0, 10f - .6f * k, .05f * k * k);
            Run(st, Vector3.down, 3f, 60f);
            Assert.Less(st.LastMaxOffset, 1e-3f, "standing, the strand keeps its authored shape");
            // An idle nod (8 degrees) is under the tilt threshold: still the authored shape.
            var nod = Quaternion.AngleAxis(8f, Vector3.right) * Vector3.down;
            Run(st, nod, 3f, 60f);
            Assert.Less(st.LastMaxOffset, 1e-3f, "a small nod keeps the authored shape");
            // A battle stance leans the head 30-35 degrees (Yuna, Kimahri live): still standing, still authored.
            var stance = Quaternion.AngleAxis(35f, Vector3.right) * Vector3.down;
            Assert.AreEqual(0f, HairStrandSolver.HangAmount(stance), 1e-4f, "a battle stance is standing");
            Run(st, stance, 3f, 60f);
            Assert.Less(st.LastMaxOffset, 1e-3f, "a battle stance keeps the authored shape");
            // Lying on the back (90 degrees) hangs fully.
            Assert.AreEqual(1f, HairStrandSolver.HangAmount(Vector3.right), 1e-4f, "lying down hangs fully");
            // And the shader's blend leaves a vertex where it was.
            HairStrandSolver.WriteRows(st);
            var p = st.Rest[3] + new Vector3(.05f, 0, 0);
            Assert.Less((HairStrandSolver.Apply(st.Rows, 0, .6f, p) - p).magnitude, 1e-3f);
        }

        [Test]
        public void LyingDownTheBraidFallsToTheGroundSide()
        {
            // Lying on her back: the head's authored down points along the ground (+x); the braid, authored hanging,
            // lies along +x too. Gravity must take it down to the ground side.
            var st = Strand(new Vector3(0, 1, 0), Vector3.right);
            Run(st, Vector3.right, 3f, 60f);
            Vector3 root = st.Pos[0], tip = st.Pos[K - 1];
            Assert.Less(tip.y, root.y - 1.5f, $"the tip hangs below the root (root {root}, tip {tip})");
            Assert.AreEqual(3f, ChainLength(st), 1e-3f, "segment lengths are kept");
        }

        [Test]
        public void UpsideDownTheBraidStillHangsDown()
        {
            // azit04's worst case: the head's down points up, so the authored braid points straight up.
            var st = Strand(new Vector3(0, 1, 0), Vector3.up);
            Run(st, Vector3.up, 3f, 60f);
            Assert.Less(st.Pos[K - 1].y, st.Pos[0].y, "the tip ends below the root, not sticking up");
        }

        [Test]
        public void TheFloorStopsAHangingBraid()
        {
            var st = Strand(new Vector3(0, 1, 0), Vector3.right);
            Run(st, Vector3.right, 3f, 60f, floorY: .2f);
            for (int k = 0; k < K; k++) Assert.GreaterOrEqual(st.Pos[k].y, .2f - 1e-4f, $"node {k} above the floor");
        }

        [Test]
        public void AFloorAboveTheHeadDropsToTheBottomOfTheHead()
        {
            // Lying with the root lifted above the head (a hip-rooted lying motion): the floor must not sit above
            // the head, or the strands would be pushed up against gravity.
            var c = new HairColliders(new Vector3(0, 1, 0), .5f, false, Vector3.zero, Vector3.zero, Vector3.zero, 0f);
            Assert.AreEqual(.5f, HairStrandSolver.FloorFor(1.3f, c), 1e-5f);
            Assert.AreEqual(.2f, HairStrandSolver.FloorFor(.2f, c), 1e-5f, "a floor below the head stays");
        }

        [Test]
        public void ATeleportOrCutResetsToRest()
        {
            var st = Strand(new Vector3(0, 1, 0), Vector3.right);
            Run(st, Vector3.right, 1f, 60f);
            Assert.IsFalse(st.LastSnapped);
            Place(st, new Vector3(200, 1, 0), Vector3.right);
            HairStrandSolver.Step(st, Vector3.right, None, float.NegativeInfinity, 1f / 60f, snap: false);
            Assert.IsTrue(st.LastSnapped, "a jump far past the strand's length resets");
            Assert.Less((st.Pos[0] - st.Rest[0]).magnitude, 1e-4f);
            Assert.Less(st.Pos[K - 1].x, 205f, "reset to the hanging target, not swinging in from the old place");
            // A cut (room change, camera cut, load) resets however close.
            HairStrandSolver.Step(st, Vector3.right, None, float.NegativeInfinity, 1f / 60f, snap: true);
            Assert.IsTrue(st.LastSnapped);
            foreach (var v in st.Vel) Assert.AreEqual(Vector3.zero, v, "no velocity carried over a reset");
        }

        [Test]
        public void SettlesTheSameAt30To240FpsAndX1ToX8()
        {
            Vector3 Settle(float fps, float speed)
            {
                // Standing (authored shape, straight out), then lying down: the strand swings down and settles.
                var st = Strand(new Vector3(0, 1, 0), Vector3.right);
                HairStrandSolver.Step(st, Vector3.down, None, float.NegativeInfinity, 0f, snap: true);
                float worst = 0f;
                float dt = speed / fps;
                for (int i = 0; i < Mathf.CeilToInt(4f * fps / speed); i++)
                {
                    Vector3 before = st.Pos[K - 1];
                    HairStrandSolver.Step(st, Vector3.right, None, float.NegativeInfinity, dt, snap: false);
                    foreach (var p in st.Pos) Assert.IsTrue(float.IsFinite(p.x + p.y + p.z), $"finite at {fps} fps x{speed}");
                    worst = Mathf.Max(worst, (st.Pos[K - 1] - before).magnitude);
                }
                // A frame never moves the tip more than the chain is long (no explosion).
                Assert.Less(worst, 3f, $"bounded tip motion at {fps} fps x{speed}");
                return st.Pos[K - 1];
            }
            var reference = Settle(60f, 1f);
            foreach (float fps in new[] { 30f, 60f, 144f, 240f })
                foreach (float speed in new[] { 1f, 2f, 4f, 8f })
                    Assert.Less((Settle(fps, speed) - reference).magnitude, .05f, $"{fps} fps x{speed} settles where 60 fps x1 does");
        }

        [Test]
        public void PausedTheStrandHoldsItsShapeOnItsRoot()
        {
            var st = Strand(new Vector3(0, 1, 0), Vector3.right);
            Run(st, Vector3.right, 2f, 60f);
            var shape = st.Pos[K - 1] - st.Pos[0];
            Place(st, new Vector3(.5f, 1, 0), Vector3.right);
            HairStrandSolver.Step(st, Vector3.right, None, float.NegativeInfinity, 0f, snap: false);
            Assert.Less((st.Pos[K - 1] - st.Pos[0] - shape).magnitude, 1e-3f, "same shape");
            Assert.Less((st.Pos[0] - st.Rest[0]).magnitude, 1e-4f, "carried by its root");
            // Review (B305): resuming after the body moved during the pause is not a jump (no kick from the old place).
            HairStrandSolver.Step(st, Vector3.right, None, float.NegativeInfinity, 1f / 60f, snap: false);
            Assert.Less((st.Pos[K - 1] - st.Pos[0] - shape).magnitude, .05f, "the first step after a pause does not kick");
        }

        [Test]
        public void PausedTheStrandTurnsWithTheHead()
        {
            // The game clock stands still (a battle close-up, a held menu) while the skeleton still moves: a strand
            // hanging from a turning head must stay in its authored place on the head, not keep its old world direction
            // (Yuna's beaded tie swung 1 unit off its rest shape, into her hair, in battle close-ups).
            var st = Strand(new Vector3(0, 10, 0), new Vector3(0, -1, .3f));
            Run(st, Vector3.down, 1f, 60f);
            Assert.Less(st.LastMaxOffset, 1e-3f, "settled on the authored shape");
            var turn = Quaternion.AngleAxis(30f, Vector3.up);
            for (int k = 0; k < K; k++) st.Rest[k] = st.Rest[0] + turn * (st.Rest[k] - st.Rest[0]);
            HairStrandSolver.Step(st, Vector3.down, None, float.NegativeInfinity, 0f, snap: false);
            Assert.Less(st.LastMaxOffset, 1e-3f, "paused, the strand turns with the head");
        }

        [Test]
        public void TheRootStaysOnTheSkinWhateverTheChainDoes()
        {
            var st = Strand(new Vector3(0, 1, 0), Vector3.right);
            Run(st, Vector3.right, 2f, 60f);
            HairStrandSolver.WriteRows(st);
            var pin = st.Rest[0] + new Vector3(0, 0, .05f);
            Assert.AreEqual(pin, HairStrandSolver.Apply(st.Rows, 0, 0f, pin), "a pinned vertex (u = 0) does not move");
            // A vertex at the tip follows the tip node.
            Assert.Less((HairStrandSolver.Apply(st.Rows, 0, 1f, st.Rest[K - 1]) - st.Pos[K - 1]).magnitude, .05f);
        }

        [Test]
        public void TheHeadSphereKeepsTheStrandOutOfTheFace()
        {
            // Lying with the head beside the braid: the braid may not fall through the head.
            var st = Strand(new Vector3(0, 1, 0), Vector3.right);
            var head = new HairColliders(new Vector3(1.5f, 0f, 0f), .9f, false, Vector3.zero, Vector3.zero, Vector3.zero, 0f);
            HairStrandSolver.Step(st, Vector3.right, head, float.NegativeInfinity, 0f, snap: true);
            for (int i = 0; i < 180; i++) HairStrandSolver.Step(st, Vector3.right, head, float.NegativeInfinity, 1f / 60f, snap: false);
            for (int k = 1; k < K; k++)
            {
                float allowed = Mathf.Min(.9f, (st.Rest[k] - head.HeadCenter).magnitude * .98f);
                Assert.GreaterOrEqual((st.Pos[k] - head.HeadCenter).magnitude, allowed - 1e-3f, $"node {k} outside the head");
            }
        }

        [Test]
        public void WalkingAtASteadySpeedKeepsTheAuthoredShape()
        {
            // Review (B305): the spring damps velocity against its moving target, not against the world. A character
            // walking or running at a steady speed carries the braid with it; damping world velocity made the strand
            // trail behind by (damping / stiffness) x speed for as long as it moved (a steady wind).
            foreach (float fps in new[] { 30f, 60f, 240f })
            {
                var st = new HairStrandState(1);
                Vector3 velocity = new Vector3(6f, 0f, 0f);
                void Lay(float t) { for (int k = 0; k < K; k++) st.Rest[k] = velocity * t + new Vector3(0, 10f - .6f * k, .05f * k * k); }
                Lay(0f);
                HairStrandSolver.Step(st, Vector3.down, None, float.NegativeInfinity, 0f, snap: true);
                float dt = 1f / fps;
                for (int i = 1; i <= Mathf.CeilToInt(3f * fps); i++)
                {
                    Lay(i * dt);
                    HairStrandSolver.Step(st, Vector3.down, None, float.NegativeInfinity, dt, snap: false);
                }
                Assert.Less(st.LastMaxOffset, .02f, $"at {fps} fps a steady walk keeps the authored shape (largest offset)");
            }
        }

        [Test]
        public void ABraidSwingsOnWithWeightAfterTheBodyStops()
        {
            // Owner report (mtgz08, lane B442): Rikku's HD braids were "not hair-like enough ... very stiff". A body that
            // moves the braid's root one unit sideways in a quarter second and stops must leave the braid swinging on past
            // its rest shape (follow-through) and still moving a second later, without flapping like a rope.
            foreach (float fps in new[] { 30f, 60f, 144f })
            {
                var st = Strand(new Vector3(0, 10, 0), Vector3.down);
                HairStrandSolver.Step(st, Vector3.down, None, float.NegativeInfinity, 0f, snap: true);
                float dt = 1f / fps, overshoot = 0f, late = 0f;
                for (int i = 1; i <= Mathf.CeilToInt(3f * fps); i++)
                {
                    float t = i * dt;
                    float s = Mathf.Clamp01((t - .5f) / .25f);
                    float x = .5f - .5f * Mathf.Cos(Mathf.PI * s);
                    Place(st, new Vector3(x, 10, 0), Vector3.down);
                    HairStrandSolver.Step(st, Vector3.down, None, float.NegativeInfinity, dt, snap: false);
                    float off = st.Pos[K - 1].x - st.Rest[K - 1].x;
                    if (t >= .75f) overshoot = Mathf.Max(overshoot, off);
                    if (t >= 1.75f && t <= 2.25f) late = Mathf.Max(late, Mathf.Abs(off));
                }
                Assert.Greater(overshoot, .28f, $"at {fps} fps the braid swings on past its rest shape when the body stops");
                Assert.Less(overshoot, .6f, $"at {fps} fps but not like a rope");
                Assert.Greater(late, .045f, $"at {fps} fps it is still swinging a second after the stop");
                Assert.Less(late, .2f, $"at {fps} fps and it is settling");
            }
        }

        [Test]
        public void AWalkStartDoesNotFlingTheStrandOverTheHead()
        {
            // Owner report (build 236, mcfr02, lane B534): "yuna while walking has crazy hair physics". Recorded live,
            // her 2.4-unit beaded tie swung up to 4.6 units off its rest shape (nearly flipped over) at x0.5, x1 and x2:
            // the strands integrated in the world, so a walk start (the root at 60 units/s within 0.15 s, about 5 g)
            // was felt in full, and nodes swung between substeps against colliders standing where the head is at the
            // frame's end. A start and a stop under the head sphere must swing the tie (follow-through) but keep its
            // tip within three quarters of its length of the target, the same at 30-144 fps and x0.5-x4, and settle.
            const float length = 2.42f;
            foreach (var (fps, speed) in new[] { (30f, 1f), (60f, .5f), (60f, 1f), (60f, 2f), (144f, 1f), (60f, 4f) })
            {
                var st = new HairStrandState(1);
                Vector3 root = Vector3.zero;
                void Lay()
                {
                    for (int k = 0; k < K; k++) st.Rest[k] = root + new Vector3(0, -2.4f * k / (K - 1), -.3f * k / (K - 1));
                }
                HairColliders Head() => new HairColliders(root + new Vector3(0, .3f, .83f), .84f, false, Vector3.zero, Vector3.zero, Vector3.zero, 0f);
                Lay();
                HairStrandSolver.Step(st, Vector3.down, Head(), float.NegativeInfinity, 0f, snap: true);
                float dt = speed / fps, worst = 0f, end = 0f;
                for (int i = 1; i <= Mathf.CeilToInt(3f * fps / speed); i++)
                {
                    float t = i * dt;
                    root = new Vector3(WalkStartStop(t), 0, 0);
                    Lay();
                    HairStrandSolver.Step(st, Vector3.down, Head(), float.NegativeInfinity, dt, snap: false);
                    Assert.IsFalse(st.LastSnapped, $"{fps} fps x{speed}: no reset at {t:0.00} s");
                    float off = (st.Pos[K - 1] - st.Target[K - 1]).magnitude;
                    worst = Mathf.Max(worst, off);
                    if (t > 2.6f) end = Mathf.Max(end, off);
                }
                Assert.Greater(worst, .3f, $"{fps} fps x{speed}: the tie still swings when the body starts and stops");
                Assert.Less(worst, .75f * length, $"{fps} fps x{speed}: the tie's tip stays within 3/4 of its length of its target");
                Assert.Less(end, .5f, $"{fps} fps x{speed}: and it is settling a second after the stop");
            }
        }

        /// <summary>Lane B534: x along a walk that starts at t = 0 and stops at 1.5 s, reaching or leaving 60 units/s in 0.15 s.</summary>
        private static float WalkStartStop(float t)
        {
            const float v = 60f, ramp = .15f;
            static float Go(float t) => t <= 0f ? 0f : t < ramp ? .5f * v / ramp * t * t : .5f * v * ramp + v * (t - ramp);
            if (t <= 1.5f) return Go(t);
            float s = t - 1.5f;
            return Go(1.5f) + (s < ramp ? v * s - .5f * v / ramp * s * s : .5f * v * ramp);
        }

        [Test]
        public void AHangingSegmentTurnsItsNormalsWithIt()
        {
            // Review (B305): a vertex on a re-hung segment is lit by a normal turned the same way (ClassicSurface.hlsl
            // turns o.normal and o.tangent with the strand rows, as ApplyDir does).
            var st = Strand(new Vector3(0, 1, 0), Vector3.right);
            Run(st, Vector3.right, 3f, 60f);
            HairStrandSolver.WriteRows(st);
            Vector3 n = Vector3.up;
            Vector3 turned = HairStrandSolver.ApplyDir(st.Rows, 0, .9f, n);
            Vector3 seg = (st.Pos[K - 1] - st.Pos[K - 2]).normalized;
            Assert.Less(Mathf.Abs(Vector3.Dot(turned.normalized, seg)), .2f, "the normal stays across the hanging segment");
            Assert.Less(Vector3.Dot(turned.normalized, n), .5f, "the normal turned with the segment");
            Assert.AreEqual(n, HairStrandSolver.ApplyDir(st.Rows, 0, 0f, n), "the root's normal does not turn");

            string shader = System.IO.File.ReadAllText(System.IO.Path.Combine(Application.dataPath, "FFXU", "Runtime", "Shaders", "ClassicSurface.hlsl"));
            int branch = shader.IndexOf("strand < (int)_FfxuStrandCount", StringComparison.Ordinal);
            Assert.That(branch, Is.GreaterThanOrEqualTo(0), "the strand branch");
            string body = shader.Substring(branch, shader.IndexOf("else if (_FfxuHairActive", branch, StringComparison.Ordinal) - branch);
            Assert.That(body, Does.Contain("nW = lerp(").And.Contain("tW = lerp("), "the strand branch turns normal and tangent");
            Assert.That(shader, Does.Contain("o.normal=nW; o.tangent=tW;"), "the varyings take the turned normal and tangent");
        }

        [Test]
        public void TheCharacterShadersStillCompile()
        {
            foreach (var name in new[] { "ClassicCharacter", "ClassicCloth" })
            {
                var shader = Resources.Load<Shader>(name);
                Assert.That(shader, Is.Not.Null, name);
                foreach (var msg in UnityEditor.ShaderUtil.GetShaderMessages(shader))
                    Assert.That(msg.severity, Is.Not.EqualTo(UnityEditor.Rendering.ShaderCompilerMessageSeverity.Error),
                        $"{name}: {msg.message} ({msg.file}:{msg.line})");
                Assert.That(UnityEditor.ShaderUtil.ShaderHasError(shader), Is.False, name);
            }
        }

        [Test]
        public void AStepAllocatesNothing()
        {
            var st = Strand(new Vector3(0, 1, 0), Vector3.right);
            Run(st, Vector3.right, .5f, 60f);
            HairStrandSolver.WriteRows(st);
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 200; i++)
            {
                HairStrandSolver.Step(st, Vector3.right, None, 0f, 1f / 60f, snap: false);
                HairStrandSolver.WriteRows(st);
            }
            Assert.AreEqual(0, GC.GetAllocatedBytesForCurrentThread() - before, "bytes allocated by 200 steps");
        }

        private static float ChainLength(HairStrandState st)
        {
            float l = 0f;
            for (int k = 1; k < K; k++) l += (st.Pos[k] - st.Pos[k - 1]).magnitude;
            return l;
        }
    }
}
