// FFXU (lane B425, ko-body): a KO'd body lies on the floor (no cloth props, no sleep in the air, knees that bend) and
// the battle's own idle camera keeps it in frame.
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using FFXU.Runtime;
using FFXU.Runtime.Battle.Ragdolls;
using FFXU.Runtime.Cameras;
using NUnit.Framework;
using UnityEngine;
using Camera = UnityEngine.Camera;

namespace FFXU.Tests
{
    public sealed class KoBodyTests
    {
        // ---- 1. cloth (ribbons, coat tails) carries no weight: no ribbon body, no capsule round a ribbon -------------

        /// <summary>
        /// A classic model: hips and chest skinned as boxes on submesh 0, and a two-bone ribbon hanging off the chest's
        /// back skinned on submesh 1 (cloth when <paramref name="clothMask"/>), as Rikku's and Yuna's sashes are.
        /// </summary>
        private static (GameObject Root, ClassicLibrary.Instance Model, List<Transform> Bones, List<int> Parents, List<Matrix4x4> Rests)
            RibbonModel(bool clothMask)
        {
            var root = new GameObject("chr ribbon");
            Transform Bone(string name, Transform under, Vector3 local)
            {
                var t = new GameObject(name).transform; t.SetParent(under, false); t.localPosition = local; return t;
            }
            var hips = Bone("hips", root.transform, new Vector3(0, 10, 0));
            var chest = Bone("chest", hips, new Vector3(0, 4, 0));
            var head = Bone("head", chest, new Vector3(0, 3, 0));
            var ribbon = Bone("ribbon", chest, new Vector3(0, -1, -2.6f));
            var ribbon2 = Bone("ribbon2", ribbon, new Vector3(0, -4, -.5f));
            var bones = new List<Transform> { hips, chest, head, ribbon, ribbon2 };
            var parents = new List<int> { -1, 0, 1, 1, 3 };
            var rests = bones.Select(b => Matrix4x4.TRS(b.localPosition, b.localRotation, b.localScale)).ToList();

            var meshGo = new GameObject("Body"); meshGo.transform.SetParent(root.transform, false);
            var verts = new List<Vector3>(); var weights = new List<BoneWeight>();
            var body = new List<int>(); var cloth = new List<int>();
            void Box(List<int> into, Vector3 centre, Vector3 half, int bone)
            {
                int o = verts.Count;
                for (int i = 0; i < 8; i++)
                {
                    verts.Add(centre + Vector3.Scale(half, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1)));
                    weights.Add(new BoneWeight { boneIndex0 = bone, weight0 = 1 });
                }
                int[] f = { 0, 2, 1, 1, 2, 3, 4, 5, 6, 5, 7, 6, 0, 1, 4, 1, 5, 4, 2, 6, 3, 3, 6, 7, 0, 4, 2, 2, 4, 6, 1, 3, 5, 3, 7, 5 };
                foreach (int k in f) into.Add(o + k);
            }
            Box(body, new Vector3(0, 11, 0), new Vector3(1.5f, 1.5f, 1), 0);
            Box(body, new Vector3(0, 14, 0), new Vector3(1.6f, 2, 1), 1);
            Box(body, new Vector3(0, 17.5f, 0), new Vector3(1, 1.2f, 1), 2);
            // the ribbon: long and wide, so by area it would carry real weight
            Box(cloth, new Vector3(0, 11, -2.8f), new Vector3(1.2f, 2.5f, .1f), 3);
            Box(cloth, new Vector3(0, 7, -3.2f), new Vector3(1.2f, 2.5f, .1f), 4);
            var mesh = new Mesh { name = "ribbon_test", subMeshCount = 2 };
            mesh.SetVertices(verts);
            mesh.boneWeights = weights.ToArray();
            mesh.SetTriangles(body, 0);
            mesh.SetTriangles(cloth, 1);
            mesh.bindposes = bones.Select(b => b.worldToLocalMatrix * meshGo.transform.localToWorldMatrix).ToArray();
            var skin = meshGo.AddComponent<SkinnedMeshRenderer>();
            skin.sharedMesh = mesh; skin.bones = bones.ToArray(); skin.rootBone = hips;
            var model = new ClassicLibrary.Instance(root);
            model.Parts.Add(new ClassicLibrary.Part(skin, mesh, default, 0, 0, clothSubmeshes: clothMask ? new[] { false, true } : null));
            return (root, model, bones, parents, rests);
        }

        [Test]
        public void ClothSkinCarriesNoWeightSoNoRibbonBecomesABodyOrPropsTheChest()
        {
            var (root, model, bones, parents, rests) = RibbonModel(clothMask: true);
            var (plainRoot, plainModel, plainBones, _, plainRests) = RibbonModel(clothMask: false);
            try
            {
                var bind = new Matrix4x4[bones.Count]; var skin = new SkinMoment[bones.Count];
                Assert.That(RagdollPlan.Measure(model, bones, parents, rests, bind, skin, out float size), Is.True);
                var plainBind = new Matrix4x4[bones.Count]; var plainSkin = new SkinMoment[bones.Count];
                Assert.That(RagdollPlan.Measure(plainModel, plainBones, parents, plainRests, plainBind, plainSkin, out float plainSize), Is.True);

                // without the mask the ribbon weighs (the control), with it nothing of it is carried
                Assert.That(plainSkin[3].W + plainSkin[4].W, Is.GreaterThan(0), "control: an unmasked ribbon carries skin");
                Assert.That(skin[3].W, Is.EqualTo(0), "the ribbon bone carries no skin");
                Assert.That(skin[4].W, Is.EqualTo(0), "the ribbon's end carries no skin");
                for (int b = 0; b < 3; b++) Assert.That(skin[b].W, Is.EqualTo(plainSkin[b].W).Within(1e-3f), $"body bone {b} as before");
                // cloth still counts in the model's size, so every other measure stays as it was
                Assert.That(size, Is.EqualTo(plainSize).Within(1e-4f), "the model's size");

                var plan = RagdollPlan.Build(parents.ToArray(), bind, skin, size);
                Assert.That(plan.Bodies.Any(p => p.Lead == 3 || p.Lead == 4), Is.False, "no body is made for a ribbon bone");
                // no capsule reaches back to where the ribbon hangs (behind the chest, its front face at z -2.7)
                foreach (var p in plan.Bodies)
                {
                    float back = p.Centre.z - Mathf.Abs(p.Axis.normalized.z) * (p.Height / 2 - p.Radius) - p.Radius;
                    Assert.That(back, Is.GreaterThan(-2.2f), $"body led by bone {p.Lead} reaches the ribbon (z {back:F2})");
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
                UnityEngine.Object.DestroyImmediate(plainRoot);
            }
        }

        // ---- 2. a knee helper bone never turns the thigh into a stiff trunk ------------------------------------------

        /// <summary>
        /// A humanoid whose legs carry the helper bones of FFX's party models: a kneecap and a knee bone off the thigh's
        /// end, a second knee at the knee's place, the shin's skin on its own bone off the knee, the ankle and foot off
        /// the second knee. Each bone's skin is points along it to its first child, weighing <c>mass</c>.
        /// </summary>
        private static (int[] Parents, Matrix4x4[] Bind, SkinMoment[] Skin, List<string> Names) KneeHelperHumanoid()
        {
            var names = new List<string>(); var parents = new List<int>(); var places = new List<Vector3>(); var mass = new List<float>();
            int Add(string n, int p, Vector3 at, float m) { names.Add(n); parents.Add(p); places.Add(at); mass.Add(m); return names.Count - 1; }
            int root = Add("root", -1, Vector3.zero, 0);
            int hips = Add("hips", root, new Vector3(0, 10, 0), 8);
            int spine = Add("spine", hips, new Vector3(0, 12, 0), 8);
            int chest = Add("chest", spine, new Vector3(0, 14, 0), 9);
            int neck = Add("neck", chest, new Vector3(0, 16, 0), 2);
            Add("head", neck, new Vector3(0, 16.6f, 0), 14);
            foreach (float side in new[] { -1f, 1f })
            {
                int sh = Add("shoulder", chest, new Vector3(side * 1.2f, 15.5f, 0), 1);
                int arm = Add("arm", sh, new Vector3(side * 2, 15.5f, 0), 3.5f);
                int fore = Add("forearm", arm, new Vector3(side * 5, 15.5f, 0), 3);
                int hand = Add("hand", fore, new Vector3(side * 8, 15.5f, 0), 1.2f);
                for (int f = 0; f < 3; f++) Add("finger", hand, new Vector3(side * 8.8f, 15.5f, f * .2f - .2f), .1f);
                int thigh = Add("thigh", hips, new Vector3(side * 1, 10, 0), 9);
                Add("kneecap", thigh, new Vector3(side * 1, 5.2f, 0), .5f);
                int knee = Add("knee", thigh, new Vector3(side * 1, 5.2f, .05f), 1.8f);
                int knee2 = Add("knee2", knee, new Vector3(side * 1, 5.2f, .05f), 0);
                int foot = Add("foot", knee2, new Vector3(side * 1, .6f, 0), 2.5f);
                Add("toe", foot, new Vector3(side * 1, .2f, 1.2f), 2);
                Add("ankle", knee2, new Vector3(side * 1, 2, 0), 1.8f);
                Add("shinskin", knee, new Vector3(side * 1, 3.4f, 0), 3.8f);
            }
            int n = names.Count;
            var skin = new SkinMoment[n];
            for (int i = 0; i < n; i++)
            {
                if (mass[i] <= 0) continue;
                int child = parents.IndexOf(i);
                var a = places[i];
                var b = child >= 0 && (places[child] - a).sqrMagnitude > 1e-4f ? places[child] : a + Vector3.down * .6f;
                const int count = 40;
                for (int p = 0; p < count; p++)
                {
                    float t = (p + .5f) / count;
                    var around = new Vector3(Mathf.Cos(p * 2.4f), 0, Mathf.Sin(p * 2.4f)) * .4f;
                    skin[i].Add(Vector3.Lerp(a, b, t) + around, mass[i] / count);
                }
            }
            return (parents.ToArray(), places.Select(p => Matrix4x4.Translate(p)).ToArray(), skin, names);
        }

        [Test]
        public void AKneeHelperBoneLeavesTheThighALimbThatBendsAtTheKnee()
        {
            var (parents, bind, skin, names) = KneeHelperHumanoid();
            var plan = RagdollPlan.Build(parents, bind, skin, 18f);
            string Describe() => string.Join("; ", plan.Bodies.Select((b, i) => $"{i} {names[b.Lead]} {b.Joint} <- {b.Parent}"));
            var thighs = Enumerable.Range(0, plan.Bodies.Length).Where(b => names[plan.Bodies[b].Lead] == "thigh").ToList();
            Assert.That(thighs.Count, Is.EqualTo(2), "a body for each thigh: " + Describe());
            foreach (int thigh in thighs)
            {
                Assert.That(plan.Bodies[thigh].Joint, Is.EqualTo(RagdollJoint.LimbRoot), "the thigh swings at the hip: " + Describe());
                var below = Enumerable.Range(0, plan.Bodies.Length).Where(b => plan.Bodies[b].Parent == thigh).ToList();
                Assert.That(below.Count, Is.EqualTo(1), "one body below the thigh (the shin), not a knee helper beside it: " + Describe());
                var shin = plan.Bodies[below[0]];
                Assert.That(shin.Joint, Is.EqualTo(RagdollJoint.LimbMiddle), "the knee bends: " + Describe());
                Assert.That(names[shin.Lead], Is.Not.EqualTo("kneecap"), "the kneecap is no body: " + Describe());
                // the foot hangs off the shin (a body of its own below the knee), not off the thigh
                Assert.That(Enumerable.Range(0, plan.Bodies.Length).Count(b => plan.Bodies[b].Parent == below[0]), Is.EqualTo(1),
                    "the foot below the shin: " + Describe());
            }
            Assert.That(plan.Bodies.Count(b => b.Joint == RagdollJoint.Trunk && names[b.Lead] == "thigh"), Is.EqualTo(0), Describe());
        }

        // ---- 3. a body never sleeps off the floor --------------------------------------------------------------------

        private sealed class Scene : IDisposable
        {
            public readonly List<GameObject> Owned = new();
            private readonly Vector3 _gravity = Physics.gravity;
            private readonly SimulationMode _mode = Physics.simulationMode;
            private readonly float _offset = Physics.defaultContactOffset, _bounce = Physics.bounceThreshold, _sleep = Physics.sleepThreshold,
                _depenetration = Physics.defaultMaxDepenetrationVelocity;
            private readonly int _iterations = Physics.defaultSolverIterations, _velocityIterations = Physics.defaultSolverVelocityIterations;
            public Scene() => RagdollDirector.ConfigurePhysics();
            public void Dispose()
            {
                foreach (var go in Owned) if (go != null) UnityEngine.Object.DestroyImmediate(go);
                Physics.gravity = _gravity; Physics.simulationMode = _mode; Physics.defaultContactOffset = _offset; Physics.bounceThreshold = _bounce;
                Physics.sleepThreshold = _sleep; Physics.defaultMaxDepenetrationVelocity = _depenetration;
                Physics.defaultSolverIterations = _iterations; Physics.defaultSolverVelocityIterations = _velocityIterations;
            }
        }

        /// <summary>The knee-helper humanoid as a rig on its own bones, standing with its feet at <paramref name="height"/>.</summary>
        private static RagdollRig StandingRig(Scene scene, float height)
        {
            var (parents, bind, skin, names) = KneeHelperHumanoid();
            var plan = RagdollPlan.Build(parents, bind, skin, 18f);
            var holder = new GameObject("holder"); scene.Owned.Add(holder);
            holder.transform.position = new Vector3(0, height, 0);
            var bones = new List<Transform>();
            for (int i = 0; i < names.Count; i++)
            {
                var go = new GameObject(names[i]);
                go.transform.SetParent(parents[i] < 0 ? holder.transform : bones[parents[i]], false);
                var at = bind[i].GetColumn(3);
                var up = parents[i] < 0 ? Vector4.zero : bind[parents[i]].GetColumn(3);
                go.transform.localPosition = (Vector3)(at - up);
                bones.Add(go.transform);
            }
            var rig = new RagdollRig(plan, bones, holder.transform, false, 70);
            var place = new Vector3[plan.Bodies.Length]; var turn = new Quaternion[plan.Bodies.Length];
            rig.Sample(place, turn);
            rig.Pose(place, turn, 1f / 30, 50);
            Physics.SyncTransforms();
            return rig;
        }

        private static GameObject Floor(Scene scene, float y)
        {
            var floor = new GameObject("floor"); scene.Owned.Add(floor);
            var box = floor.AddComponent<BoxCollider>(); box.size = new Vector3(400, 10, 400); box.center = new Vector3(0, y - 5, 0);
            return floor;
        }

        private static void Sleep(RagdollRig rig) { foreach (var part in rig.Parts) part.Body.Sleep(); }

        [Test]
        public void ABodyAsleepAboveTheFloorIsWokenAndComesToRestOnIt()
        {
            using var scene = new Scene();
            Floor(scene, 0);
            var rig = StandingRig(scene, 6);
            var body = new RagdollBody { Rig = rig };
            // PhysX put it to sleep in the air (a slow topple, or a floor that moved from under it)
            Sleep(rig);
            Assert.That(rig.Parts.All(p => p.Body.IsSleeping()), Is.True, "asleep in the air");
            var (lowest, _) = RagdollDirector.AboveFloor(rig, 0);
            Assert.That(lowest, Is.GreaterThan(4), "held 6 units above the floor");
            Assert.That(RagdollDirector.Wake(body, rig, 0), Is.True, "a body asleep above the floor is woken");
            Assert.That(rig.Parts.Any(p => p.Body.IsSleeping()), Is.False, "every part woken");
            Assert.That(body.Wakes, Is.EqualTo(1));

            // the director's rule each step pair, as RagdollDirector.Bounds runs it: the body ends on the floor
            for (int step = 0; step < 60 * 6; step++)
            {
                Physics.Simulate(RagdollClock.Step);
                if (step % 2 == 1) { rig.Stepped(); RagdollDirector.Wake(body, rig, 0); }
            }
            (lowest, _) = RagdollDirector.AboveFloor(rig, 0);
            Assert.That(lowest, Is.LessThanOrEqualTo(RagdollDirector.TouchMargin * rig.Size + .1f), "it lies on the floor");
            Assert.That(lowest, Is.GreaterThan(-1.5f), "not through it");
            rig.Destroy();
        }

        [Test]
        public void ABodyAsleepOnTheFloorIsLeftAsleepAndWakesAreCapped()
        {
            using var scene = new Scene();
            Floor(scene, 0);
            var rig = StandingRig(scene, 6);
            var body = new RagdollBody { Rig = rig };
            for (int step = 0; step < 60 * 6; step++)
            {
                Physics.Simulate(RagdollClock.Step);
                if (step % 2 == 1) { rig.Stepped(); RagdollDirector.Wake(body, rig, 0); }
            }
            Sleep(rig);
            var (lowest, raised) = RagdollDirector.AboveFloor(rig, 0);
            Assert.That(lowest, Is.LessThanOrEqualTo(RagdollDirector.TouchMargin * rig.Size), "fallen onto the floor");
            Assert.That(raised, Is.LessThanOrEqualTo(RagdollDirector.RaisedMargin * rig.Size), "no part held up");
            int before = body.Wakes;
            Assert.That(RagdollDirector.Wake(body, rig, 0), Is.False, $"lying on the floor (lowest {lowest:F2}, raised {raised:F2}): left asleep");
            Assert.That(body.Wakes, Is.EqualTo(before));
            Assert.That(rig.Parts.All(p => p.Body.IsSleeping()), Is.True, "still asleep");
            // held in the air for good (another body or a fiend under it): woken at most MostWakes times
            var held = StandingRig(scene, 40);
            var heldBody = new RagdollBody { Rig = held };
            int woken = 0;
            for (int i = 0; i < RagdollDirector.MostWakes + 4; i++)
            {
                Sleep(held);
                if (RagdollDirector.Wake(heldBody, held, 0)) woken++;
            }
            Assert.That(woken, Is.EqualTo(RagdollDirector.MostWakes), "woken at most MostWakes times a fall");
            rig.Destroy(); held.Destroy();
        }

        [Test]
        public void TheFramingSeesEveryPartOfAWholePartyLyingKod()
        {
            using var scene = new Scene();
            var bodies = new List<RagdollBody>();
            for (int i = 0; i < 3; i++) bodies.Add(new RagdollBody { Rig = StandingRig(scene, 6 + i * 20) });
            try
            {
                int parts = bodies.Sum(b => b.Rig!.Parts.Count(p => p.Body != null));
                Assert.That(2 * parts, Is.GreaterThan(64), "three lying bodies have more capsule ends than the old buffer held");
                Assert.That(KoFraming.Gather(bodies), Is.EqualTo(2 * parts), "every part of all three bodies is framed, the last body too");
            }
            finally { foreach (var b in bodies) b.Rig!.Destroy(); }
        }

        // ---- 4. the battle's own idle camera keeps a KO'd body in frame ----------------------------------------------

        private static Camera TestCamera(out GameObject go, float shift)
        {
            go = new GameObject("ko camera");
            var camera = go.AddComponent<Camera>();
            camera.aspect = 16f / 9; camera.fieldOfView = 40; camera.nearClipPlane = .5f; camera.farClipPlane = 2000;
            var p = Matrix4x4.Perspective(40, 16f / 9, .5f, 2000);
            p.m02 = shift; p.m12 = -shift * .5f; // the game's off-centre shift
            camera.projectionMatrix = p;
            go.transform.SetPositionAndRotation(new Vector3(0, 30, -60), Quaternion.Euler(15, 10, 0));
            return camera;
        }

        /// <summary>The camera as <see cref="KoFraming.Apply"/> leaves it: <paramref name="back"/> back along its view, wider.</summary>
        private static Vector3[] Viewport(Camera camera, Vector3[] points, int count, float back, float wider)
        {
            var eye = camera.transform.position; var p = camera.projectionMatrix;
            camera.transform.position = eye - camera.transform.forward * back;
            var wide = p; wide.m00 /= wider; wide.m11 /= wider;
            camera.projectionMatrix = wide;
            var seen = new Vector3[count];
            for (int i = 0; i < count; i++) seen[i] = camera.WorldToViewportPoint(points[i]);
            camera.transform.position = eye; camera.projectionMatrix = p;
            return seen;
        }

        /// <summary>
        /// How far each point is inside the frame's nearest edge, in world units across the drawn camera's view, with the
        /// camera <paramref name="back"/> back and <paramref name="wider"/> wider.
        /// </summary>
        private static float[] InsideFrame(Camera camera, Vector3[] points, float back, float wider)
        {
            var m = camera.projectionMatrix;
            var inside = new float[points.Length];
            for (int i = 0; i < points.Length; i++)
            {
                var local = camera.transform.InverseTransformPoint(points[i]);
                float d = local.z + back;
                float x = m.m00 / wider * local.x / d - m.m02, y = m.m11 / wider * local.y / d - m.m12;
                inside[i] = Mathf.Min(d * wider / m.m00 * (1 - Mathf.Abs(x)), d * wider / m.m11 * (1 - Mathf.Abs(y)));
            }
            return inside;
        }

        private static bool Fit(Camera camera, Vector3[] points, float mostBack, float mostWider, out float back, out float wider)
        {
            var m = camera.projectionMatrix;
            return KoFraming.Fit(camera.transform.position, camera.transform.rotation, m.m00, m.m02, m.m11, m.m12, camera.nearClipPlane,
                points, points.Length, null, 0, mostBack, mostWider, out back, out wider);
        }

        [TestCase(0f)]
        [TestCase(.2f)]
        public void TheFramingStepsBackJustEnoughToShowABodyOutOfFrame(float shift)
        {
            var camera = TestCamera(out var go, shift);
            try
            {
                // a body lying off the right edge of the shot, beside the party
                var body = new[] { new Vector3(105, 1, 20), new Vector3(109, 1, 30), new Vector3(107, 3, 25) };
                Assert.That(Viewport(camera, body, body.Length, 0, 1).Any(v => v.x > 1 || v.x < 0 || v.y > 1 || v.y < 0), Is.True,
                    "the body starts out of frame");
                Assert.That(Fit(camera, body, 54, 1.5f, out float back, out float wider), Is.True, "reachable within the limits");
                Assert.That(back, Is.GreaterThan(0), "it steps back");
                var seen = Viewport(camera, body, body.Length, back, wider);
                // kept this far inside each edge, in world units across the view (an eighth of a fighter: lane B441)
                float margin = KoFraming.MarginFor(KoFraming.UsualSize);
                foreach (var v in seen)
                {
                    Assert.That(v.z, Is.GreaterThan(camera.nearClipPlane), "in front");
                    Assert.That(v.x, Is.InRange(0f, 1f), $"in frame across: {v}");
                    Assert.That(v.y, Is.InRange(0f, 1f), $"in frame up and down: {v}");
                }
                // just enough: the nearest point sits the margin inside an edge
                float closest = InsideFrame(camera, body, back, wider).Min();
                Assert.That(closest, Is.EqualTo(margin).Within(.05f), "no further back than needed");
            }
            finally { UnityEngine.Object.DestroyImmediate(go); }
        }

        [Test]
        public void TheFramingWidensOnlyWhenSteppingBackIsNotEnoughAndStopsAtItsLimits()
        {
            var camera = TestCamera(out var go, 0);
            try
            {
                var body = new[] { new Vector3(90, 1, 20), new Vector3(94, 1, 30) };
                // too little room back: it widens as well, and the body is in frame
                Assert.That(Fit(camera, body, 20, KoFraming.WiderLimit(40), out float back, out float wider), Is.True);
                Assert.That(back, Is.LessThanOrEqualTo(20 + 1e-3f));
                Assert.That(wider, Is.GreaterThan(1), "it widens");
                foreach (var v in Viewport(camera, body, body.Length, back, wider)) Assert.That(v.x, Is.InRange(0f, 1f), $"in frame: {v}");
                // far beyond what the limits can show: both limits, and false (never further)
                var far = new[] { new Vector3(900, 1, 20) };
                Assert.That(Fit(camera, far, 20, 1.3f, out back, out wider), Is.False, "out of reach");
                Assert.That(back, Is.EqualTo(20)); Assert.That(wider, Is.EqualTo(1.3f));
                // a body in frame already: nothing changes
                var seen = new[] { camera.transform.position + camera.transform.forward * 40 };
                Assert.That(Fit(camera, seen, 20, 1.3f, out back, out wider), Is.True);
                Assert.That(back, Is.EqualTo(0)); Assert.That(wider, Is.EqualTo(1));
            }
            finally { UnityEngine.Object.DestroyImmediate(go); }
        }

        [Test]
        public void ABodyInFrameButUnderTheCommandMenuCountsAsOutOfViewAndTheShotStepsBackUntilItShows()
        {
            var camera = TestCamera(out var go, 0);
            try
            {
                // the command menu as the 1280x720 stills show it: the lower-left corner of the frame, to 22% across and
                // 41% up (build 198: KO'd Yuna and Lulu lay whole in the frame, under it)
                var menu = new[] { new Vector3(-1, -.55f, -.17f) };
                Vector2 Ndc(Vector3 v) => new Vector2(v.x * 2 - 1, v.y * 2 - 1);
                // a body lying low on the left, in the frame
                var eye = camera.transform.position; var fwd = camera.transform.forward; var right = camera.transform.right;
                var up = camera.transform.up;
                var at = eye + fwd * 50 - right * 22 - up * 14;
                var body = new[] { at, at + right * 3, at + fwd * 2 };
                var seen = Viewport(camera, body, body.Length, 0, 1);
                Assert.That(seen.All(v => v.x > 0 && v.x < 1 && v.y > 0 && v.y < 1 && v.z > 0), Is.True, "whole body in the frame");
                Assert.That(seen.All(v => KoFraming.Covered(Ndc(v), menu, 1)), Is.True, "and all of it under the menu");
                // without the menu it needs nothing; with it, it steps back until the body clears the menu's corner
                Assert.That(Fit(camera, body, 54, 1, out float back, out _), Is.True);
                Assert.That(back, Is.EqualTo(0), "in frame, nothing covers it: nothing to do");
                var m = camera.projectionMatrix;
                Assert.That(KoFraming.Fit(eye, camera.transform.rotation, m.m00, m.m02, m.m11, m.m12, camera.nearClipPlane, body, body.Length,
                    menu, 1, 54, 1, out back, out float wider), Is.True, "reachable");
                Assert.That(back, Is.GreaterThan(0), "it steps back");
                seen = Viewport(camera, body, body.Length, back, wider);
                foreach (var v in seen)
                {
                    Assert.That(KoFraming.Covered(Ndc(v), menu, 1), Is.False, $"clear of the menu: {v}");
                    Assert.That(v.x, Is.InRange(0f, 1f)); Assert.That(v.y, Is.InRange(0f, 1f));
                }
            }
            finally { UnityEngine.Object.DestroyImmediate(go); }
        }

        [Test]
        public void TheWideningLimitIsFifteenDegreesAndNeverPastTheWidest()
        {
            float tan(float deg) => Mathf.Tan(deg * .5f * Mathf.Deg2Rad);
            Assert.That(KoFraming.WiderLimit(40), Is.EqualTo(tan(55) / tan(40)).Within(1e-4f));
            Assert.That(KoFraming.WiderLimit(70), Is.EqualTo(tan(75) / tan(70)).Within(1e-4f));
            Assert.That(KoFraming.WiderLimit(KoFraming.WidestFov), Is.EqualTo(1));
            Assert.That(KoFraming.WiderLimit(90), Is.EqualTo(1), "a view already wider than the widest never widens");
        }

        [Test]
        public void OnlyTheBattlesOwnIdleShotIsMovedNeverACameraTheGameMoves()
        {
            static bool Shot(bool battle = true, bool game = true, bool closeUp = false, bool valid = true, bool inBattle = true, int showing = 2,
                bool moving = false, bool pending = false, bool acting = false) =>
                KoFraming.OwnShot(battle, game, closeUp, valid, inBattle, showing, moving, pending, acting);
            Assert.That(Shot(), Is.True, "the idle shot, standing still, no action");
            Assert.That(Shot(moving: true), Is.False, "the game moves its camera");
            Assert.That(Shot(pending: true), Is.False, "a pick on its way");
            Assert.That(Shot(acting: true), Is.False, "an action plays (its own camera)");
            Assert.That(Shot(showing: -1), Is.False, "a script's or a summon's camera");
            Assert.That(Shot(valid: false), Is.False, "no camera record");
            Assert.That(Shot(inBattle: false), Is.False, "not the battle's cameras");
            Assert.That(Shot(game: false), Is.False, "first or third person: FFXU's other cameras");
            Assert.That(Shot(closeUp: true), Is.False, "a close-up");
            Assert.That(Shot(battle: false), Is.False, "the field");
        }

        /// <summary>An "FXBC" battle-camera record: in battle, the idle shot <paramref name="showing"/> standing still (or moving).</summary>
        private static byte[] CameraRecord(int showing, bool moving)
        {
            const int shots = 3;
            var b = new byte[FFXU.Runtime.UI.Battle.BattleCameras.Header + FFXU.Runtime.UI.Battle.BattleCameras.ShotBytes * shots];
            b[0] = (byte)'F'; b[1] = (byte)'X'; b[2] = (byte)'B'; b[3] = (byte)'C';
            b[4] = 1; b[6] = 1; b[8] = shots; b[9] = shots - 1; b[10] = 0xff;
            b[76] = (byte)showing; b[78] = (byte)(moving ? 1 : 0);
            return b;
        }

        [Test]
        public void WhenTheLastBodyLeavesTheIdleShotTheFramingEasesBackInsteadOfSnapping()
        {
            // lane B425 review: a KO'd fighter swapped out (or getting up) while the battle's idle shot still shows: the
            // framing must ease back to the game's camera, not jump there in one frame
            var go = new GameObject("ko camera");
            var hud = new FFXU.Runtime.UI.BattleHudView(new UnityEngine.UIElements.VisualElement());
            try
            {
                var camera = go.AddComponent<Camera>();
                camera.fieldOfView = 40;
                var record = CameraRecord(showing: 1, moving: false);
                Assert.That(hud.Cameras.Parse(record, record.Length), Is.True);
                var s = new FFXU.Api.Snapshot();
                s.World.Battle = true;
                Assert.That(RagdollDirector.Instance?.Bodies.Any(b => b.Limp) ?? false, Is.False, "no body lies (it just left)");
                KoFraming.SetForTest(30, 1.2f);
                go.transform.position = Vector3.zero;
                KoFraming.Apply(camera, s, 1f / 60, gameMode: true, closeUp: false);
                Assert.That(KoFraming.Back, Is.GreaterThan(25f).And.LessThan(30f), "eased one frame's worth back, not snapped to the game's camera");
                Assert.That(KoFraming.Wider, Is.GreaterThan(1.1f).And.LessThan(1.2f));
                Assert.That(KoFraming.Adjusting, Is.True);
                Assert.That(KoFraming.WantsCameras, Is.True, "the idle shot is still read while the framing lets go");
                // over a couple of seconds it is all the way back
                for (int i = 0; i < 180; i++) KoFraming.Apply(camera, s, 1f / 60, true, false);
                Assert.That(KoFraming.Back, Is.EqualTo(0)); Assert.That(KoFraming.Wider, Is.EqualTo(1)); Assert.That(KoFraming.Adjusting, Is.False);
                Assert.That(KoFraming.WantsCameras, Is.False, "and then nothing more is read");

                // the game moves its camera (an action, a summon) or the battle ends: let go at once, as before
                KoFraming.SetForTest(30, 1.2f);
                record = CameraRecord(showing: 1, moving: true);
                hud.Cameras.Parse(record, record.Length);
                KoFraming.Apply(camera, s, 1f / 60, true, false);
                Assert.That(KoFraming.Back, Is.EqualTo(0), "the game moves its camera: given back at once");
                KoFraming.SetForTest(30, 1.2f);
                record = CameraRecord(showing: 1, moving: false);
                hud.Cameras.Parse(record, record.Length);
                s.World.Battle = false;
                KoFraming.Apply(camera, s, 1f / 60, true, false);
                Assert.That(KoFraming.Back, Is.EqualTo(0), "the battle ends: given back at once");
            }
            finally
            {
                KoFraming.Reset();
                hud.Dispose();
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void TheSettingIsOnByDefault()
        {
            Assert.That(new UserSettings().KoFraming, Is.True, "on by default");
        }
    }
}
