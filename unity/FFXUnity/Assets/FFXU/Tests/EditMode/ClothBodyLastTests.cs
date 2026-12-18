// FFXU (lane B534, review): the body wins last in the C# cloth: on every substep (with big steps too), and on a start.
#nullable enable

using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using FFXU.Runtime;
using FFXU.Runtime.Animation;
using FFXU.Runtime.Effects;
using FFXU.Runtime.Looks.ModelDetail;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace FFXU.Tests.EditMode
{
    public sealed class ClothBodyLastTests
    {
        private readonly List<GameObject> _made = new();
        private readonly List<Transform> _thighs = new();
        private readonly List<Mesh> _meshes = new();
        private Transform _thigh = null!;   // the first rig's
        private Matrix4x4[] _bind = null!;
        private float _radius;
        private bool _bodyLast = true;

        [SetUp]
        public void SetUp() => _bodyLast = ClothFallback.BodyLast;

        [TearDown]
        public void TearDown()
        {
            ClothFallback.BodyLast = _bodyLast;
            foreach (var go in _made) if (go != null) UnityEngine.Object.DestroyImmediate(go);
            _made.Clear();
            foreach (var mesh in _meshes) if (mesh) UnityEngine.Object.DestroyImmediate(mesh);
            _meshes.Clear();
            _thighs.Clear();
            _thigh = null!;
            ClothFallback.ClearCaches();
        }

        /// <summary>Turns every rig's thigh.</summary>
        private void Pose(Quaternion local)
        {
            foreach (var thigh in _thighs) thigh.localRotation = local;
        }

        /// <summary>
        /// The lane's rig: a skirt (a tube of 16 slots round and 6 deep, radius 2, its waist row pinned to the hips bone)
        /// as a cloth part of its own, and a leg (radius 0.8) as the model's other part on a thigh bone. Returns the skirt's
        /// C# cloth, with one body capsule: the leg's. A test may make more than one: they all pose together.
        /// </summary>
        private ClothFallback.State SkirtWithALeg()
        {
            var root = new GameObject("model");
            _made.Add(root);
            var hips = new GameObject("hips").transform;
            hips.SetParent(root.transform, false);
            var thigh = new GameObject("thigh").transform;
            thigh.SetParent(hips, false);
            thigh.localPosition = new Vector3(0.9f, -1f, 0f);
            if (_thighs.Count == 0) _thigh = thigh;
            _thighs.Add(thigh);
            var bones = new[] { hips, thigh };
            var bind = new[] { Matrix4x4.identity, thigh.worldToLocalMatrix * root.transform.localToWorldMatrix };
            if (_thighs.Count == 1) _bind = bind;
            var skirtMesh = ClothFallbackTests.SkirtMesh(16, 6, 2f);
            skirtMesh.bindposes = bind;
            var legMesh = ClothFallbackTests.LegMesh(0.9f, 0.8f, -1.2f, -6f, bind);
            _meshes.Add(skirtMesh);
            _meshes.Add(legMesh);
            SkinnedMeshRenderer Part(string name, Mesh mesh)
            {
                var go = new GameObject(name);
                go.transform.SetParent(root.transform, false);
                var smr = go.AddComponent<SkinnedMeshRenderer>();
                smr.sharedMesh = mesh;
                smr.bones = bones;
                return smr;
            }
            var skirt = Part("cloth part", skirtMesh);
            var body = Part("body part", legMesh);
            var surface = new ClothView.Surface(0, 0, 0, 16 * 6, 2);
            var item = new ClothView.Binding { Renderer = skirt, Submesh = 0, Surface = surface };
            var parts = new List<ClassicLibrary.Part>
            {
                new ClassicLibrary.Part(skirt, skirtMesh, default, 0, 0, clothSubmeshes: new[] { true }),
                new ClassicLibrary.Part(body, legMesh, default, 1, 1),
            };
            var st = ClothFallback.Prepare(item, new List<ClothView.Binding> { item }, parts: parts);
            Assert.That(st, Is.Not.Null);
            Assert.That(st!.Capsules.Length, Is.EqualTo(1), "the leg part gives the skirt one capsule");
            Assert.That(st.CapsuleRadius[0], Is.EqualTo(st.Capsules[0].Radius).Within(1e-4f), "at the leg's radius");
            _radius = st.CapsuleRadius[0];
            return st;
        }

        private void Stand(ClothFallback.State st, float dt, int frames = 60)
        {
            for (int f = 0; f < frames; f++) { Pose(Quaternion.identity); ClothFallbackTests.JobStep(st, dt, snap: f == 0); }
        }

        /// <summary>How deep the skirt's deepest free slot is in the leg as posed now, in world units.</summary>
        private float Depth(ClothFallback.State st)
        {
            ClothFallbackJob.ReadState(st);
            var m = _thigh.localToWorldMatrix * _bind[1];
            var cap = st.Capsules[0];
            Vector3 a = m.MultiplyPoint3x4(cap.A), b = m.MultiplyPoint3x4(cap.B);
            float worst = 0f;
            for (int i = 0; i < st.Topo!.Count; i++)
            {
                if (st.Topo.Rep[i] < 0 || st.Topo.Pinned[i]) continue;
                worst = Mathf.Max(worst, _radius - ClothFallback.DistanceToSegment(st.X[i], a, b));
            }
            return worst;
        }

        /// <summary>
        /// The walk of the lane's test at any frame time: the thigh swings 35° forward and back, a second each way of game
        /// time, four seconds in all. Returns the deepest the skirt goes into the leg over the frames after <paramref name="skip"/>.
        /// </summary>
        private float Walk(ClothFallback.State st, float dt, out int worstFrame, int skip = 0)
        {
            float worst = 0f;
            worstFrame = -1;
            int frames = Mathf.RoundToInt(4f / dt);
            for (int f = 0; f < frames; f++)
            {
                Pose(Quaternion.AngleAxis(35f * Mathf.Sin(f * dt * Mathf.PI), Vector3.right));
                ClothFallbackTests.JobStep(st, dt);
                float d = Depth(st);
                if (f >= skip && d > worst) { worst = d; worstFrame = f; }
            }
            return worst;
        }

        /// <summary>
        /// Review B534: the lane ended every substep with the body (the skirt stays outside a swinging leg), but a start (a
        /// cut, a warp, a load, a room change) still ended with the tether pass, and the first frame after it is drawn from
        /// the start's state. With the leg swung through the skirt, that pass pulled slots back into it.
        /// </summary>
        [Test]
        public void AStartEndsOutsideTheBodyToo()
        {
            var st = SkirtWithALeg();
            Stand(st, 1f / 60f);
            foreach (float swing in new[] { 35f, 60f })
            {
                // the restart finds the thigh swung forward, through where the skirt hangs
                Pose(Quaternion.AngleAxis(swing, Vector3.right));
                ClothFallbackTests.JobStep(st, 1f / 60f, snap: true);
                Assert.That(st.Snapped, Is.True, "the surface started again");
                float depth = Depth(st);
                TestContext.WriteLine($"a start with the leg swung {swing:0}° forward: deepest {depth:F3} units of radius {_radius:F2}");
                Assert.That(depth, Is.LessThan(0.02f * _radius), $"the first frame after a start is outside the leg (swung {swing:0}°)");
            }
        }

        /// <summary>
        /// Review B534: at ×2 and ×4 a slow frame carries a lot of game time, and the leg is posed where the frame ends while
        /// the pins still travel from where it began: the leg can jump through the skirt. Each substep still ends outside.
        /// </summary>
        [TestCase(30f, Description = "30 fps: ×2 on a 60 Hz screen's worth of game time a frame")]
        [TestCase(15f, Description = "15 fps: ×4")]
        public void BigStepsKeepTheSkirtOutsideTheLeg(float fps)
        {
            var st = SkirtWithALeg();
            float dt = 1f / fps;
            Stand(st, dt, 30);
            float worst = Walk(st, dt, out int worstFrame);
            TestContext.WriteLine($"{fps:0} fps: deepest {worst:F3} units of radius {_radius:F2} (frame {worstFrame})");
            Assert.That(worst, Is.LessThan(0.02f * _radius), $"{fps:0} fps: the skirt stays outside the swinging leg");
        }

        /// <summary>
        /// Review B534: <c>--no-cloth-body-last</c> is the check's off switch (<see cref="ClothFallback.BodyLast"/>): with it
        /// the closing tether pass is last again, and pulls slots back into the leg; with the switch on they end outside.
        /// </summary>
        [Test]
        public void TheBodyLastSwitchEndsTheSubstepsWithTheTetherPassAgain()
        {
            var st = SkirtWithALeg();
            Stand(st, 1f / 60f);
            ClothFallback.BodyLast = false;
            float without;
            try { without = Walk(st, 1f / 60f, out _, skip: 30); }
            finally { ClothFallback.BodyLast = true; }
            TestContext.WriteLine($"switch off: deepest {without:F3} units of radius {_radius:F2}");
            Assert.That(without, Is.GreaterThan(0.05f * _radius), "with the switch off the closing tether pass pulls the skirt back into the leg");
            float with = Walk(st, 1f / 60f, out _, skip: 30);
            TestContext.WriteLine($"switch on: deepest {with:F3} units of radius {_radius:F2}");
            Assert.That(with, Is.LessThan(0.02f * _radius), "with the switch on the body wins last");
        }

        /// <summary>Review B534: the self-test's per-frame depth reads the job's capsules as posed, like the list's own line.</summary>
        [Test]
        public void ThePerFrameDepthMatchesTheListsMeasure()
        {
            var st = SkirtWithALeg();
            Stand(st, 1f / 60f);
            Pose(Quaternion.AngleAxis(50f, Vector3.right));
            for (int f = 0; f < 30; f++) ClothFallbackTests.JobStep(st, 1f / 60f);
            ClothFallbackJob.ReadState(st);
            float depth = ClothFallback.Deepest(st, ClothFallbackJob.CapsulesOf(st));
            Assert.That(ClothFallbackJob.Deepest(st), Is.EqualTo(depth).Within(1e-4f), "the same capsules and slots, nothing allocated");
        }

        /// <summary>
        /// Review B534: a substep's speed is its end position against its start, so a push after the closing passes left a
        /// slot at (depth / substep): a leg that arrives deep in a skirt (the first steps of a walk, a big step, a warp)
        /// threw the skirt off it, and it took the cloth a second to come back. The push now moves the slot and takes its
        /// speed along it. Two rigs step the same frame, the switch off (the lane's order) and on, one substep each.
        /// </summary>
        [Test]
        public void TheBodysLastWordMovesASlotItDoesNotThrowIt()
        {
            var lane = SkirtWithALeg();
            var last = SkirtWithALeg();
            const float dt = 1f / 120f;   // one substep a frame: the frame ends where the body's last word left the slots
            ClothFallback.BodyLast = false;
            try { Stand(lane, dt); } finally { ClothFallback.BodyLast = true; }
            Stand(last, dt);
            // the leg arrives deep in the skirt between two frames: as one posed where a big step ends
            Pose(Quaternion.AngleAxis(60f, Vector3.right));
            ClothFallback.BodyLast = false;
            try { ClothFallbackTests.JobStep(lane, dt); } finally { ClothFallback.BodyLast = true; }
            ClothFallbackTests.JobStep(last, dt);
            ClothFallbackJob.ReadState(lane);
            ClothFallbackJob.ReadState(last);
            Vector3[] a = (Vector3[])lane.X.Clone(), b = (Vector3[])last.X.Clone();
            Vector3[] va = (Vector3[])lane.V.Clone(), vb = (Vector3[])last.V.Clone();
            int pushed = 0;
            float biggest = 0f, faster = 0f;
            for (int i = 0; i < a.Length; i++)
            {
                if (lane.Topo!.Rep[i] < 0 || lane.Topo.Pinned[i]) continue;
                float len = (b[i] - a[i]).magnitude;
                if (len < 0.02f * _radius) continue;
                pushed++;
                biggest = Mathf.Max(biggest, len);
                // the lane's order leaves the slot with its own speed; the body's last word may move it, not speed it up
                faster = Mathf.Max(faster, vb[i].magnitude - va[i].magnitude);
            }
            TestContext.WriteLine($"throw: {pushed} slots pushed, the furthest {biggest:F3} units; the most a pushed slot is "
                + $"faster than the lane's order {faster:F1} units/s (leg radius {_radius:F2})");
            Assert.That(pushed, Is.GreaterThanOrEqualTo(4), "the leg arrived in the skirt: the body's last word pushed slots");
            Assert.That(faster, Is.LessThan(0.01f), "a pushed slot is moved, not thrown: no faster than the lane's order leaves it");
        }
    }
}
