// FFXU (lane R5, ragdolls): the rig builder, the physics on the game's clock, the hand-back, and that the ragdolls
// never change the game.
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using FFXU.Api;
using FFXU.Runtime;
using FFXU.Runtime.Allocation;
using FFXU.Runtime.Battle.Ragdolls;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests
{
    public sealed partial class RagdollTests
    {
        // ---- a test skeleton: a humanoid 18 units tall, with fingers, a bone at its parent's place and a bare root ----

        private sealed class Skeleton
        {
            public readonly List<int> Parents = new();
            public readonly List<Vector3> Places = new();
            public readonly List<string> Names = new();
            public SkinMoment[] Skin = Array.Empty<SkinMoment>();
            public int Add(string name, int parent, Vector3 at) { Names.Add(name); Parents.Add(parent); Places.Add(at); return Names.Count - 1; }
            public Matrix4x4[] Bind => Places.Select(p => Matrix4x4.Translate(p)).ToArray();
        }

        private static Skeleton Humanoid()
        {
            var k = new Skeleton();
            int root = k.Add("root", -1, Vector3.zero);
            int hips = k.Add("hips", root, new Vector3(0, 10, 0));
            int hips2 = k.Add("hips2", hips, new Vector3(0, 10.05f, 0)); // at its parent's place: one joint
            int spine = k.Add("spine", hips2, new Vector3(0, 12, 0));
            int chest = k.Add("chest", spine, new Vector3(0, 14, 0));
            int neck = k.Add("neck", chest, new Vector3(0, 16, 0));
            k.Add("head", neck, new Vector3(0, 16.6f, 0));
            foreach (float side in new[] { -1f, 1f })
            {
                int shoulder = k.Add("shoulder", chest, new Vector3(side * 1.2f, 15.5f, 0));
                int arm = k.Add("arm", shoulder, new Vector3(side * 2f, 15.5f, 0));
                int fore = k.Add("forearm", arm, new Vector3(side * 5f, 15.5f, 0));
                int hand = k.Add("hand", fore, new Vector3(side * 8f, 15.5f, 0));
                for (int f = 0; f < 3; f++) k.Add("finger", hand, new Vector3(side * 8.8f, 15.5f, f * .2f - .2f));
                int thigh = k.Add("thigh", hips, new Vector3(side * 1f, 10, 0));
                int shin = k.Add("shin", thigh, new Vector3(side * 1f, 5.2f, 0));
                int foot = k.Add("foot", shin, new Vector3(side * 1f, .6f, 0));
                k.Add("toe", foot, new Vector3(side * 1f, .2f, 1.2f));
            }
            // the skin: points along each bone to its first child (or a little past its end), a radius around
            int n = k.Names.Count;
            k.Skin = new SkinMoment[n];
            var rng = new System.Random(5);
            for (int i = 0; i < n; i++)
            {
                if (i == root) continue;
                int child = k.Parents.IndexOf(i);
                var a = k.Places[i];
                var b = child >= 0 ? k.Places[child] : a + (a - k.Places[k.Parents[i]]).normalized * .6f;
                float radius = k.Names[i] switch { "head" => 1.1f, "chest" or "spine" => 1.6f, "hips" => 1.5f, "thigh" => .8f, "shin" => .6f, "finger" => .08f, _ => .5f };
                int count = k.Names[i] == "head" ? 400 : 160;
                for (int p = 0; p < count; p++)
                {
                    float t = (float)rng.NextDouble();
                    var around = new Vector3((float)rng.NextDouble() - .5f, (float)rng.NextDouble() - .5f, (float)rng.NextDouble() - .5f).normalized * radius;
                    k.Skin[i].Add(Vector3.Lerp(a, b, t) + around, 1f);
                }
            }
            return k;
        }

        [Test]
        public void PlanMakesTenToFifteenBodiesWithJointsAndLimits()
        {
            var k = Humanoid();
            var plan = RagdollPlan.Build(k.Parents.ToArray(), k.Bind, k.Skin, 18f);
            Assert.That(plan.Bodies.Length, Is.InRange(8, 15), "bodies");
            Assert.That(plan.Bodies[0].Parent, Is.EqualTo(-1));
            Assert.That(plan.Bodies[0].Joint, Is.EqualTo(RagdollJoint.Root));
            Assert.That(plan.Bodies.Count(b => b.Parent < 0), Is.EqualTo(1), "one first body");
            var joints = new HashSet<RagdollJoint>();
            for (int b = 0; b < plan.Bodies.Length; b++)
            {
                var body = plan.Bodies[b];
                Assert.That(body.Radius, Is.GreaterThan(0), $"body {b} radius");
                Assert.That(body.Height, Is.GreaterThanOrEqualTo(2 * body.Radius - 1e-4f), $"body {b} height");
                Assert.That(body.Share, Is.GreaterThanOrEqualTo(.02f - 1e-4f), $"body {b} share");
                if (b == 0) continue;
                Assert.That(body.Parent, Is.InRange(0, plan.Bodies.Length - 1));
                Assert.That(body.Parent, Is.Not.EqualTo(b));
                Assert.That(body.Swing, Is.InRange(10f, 90f), $"body {b} swing");
                Assert.That(body.Twist, Is.InRange(5f, 45f), $"body {b} twist");
                joints.Add(body.Joint);
            }
            // a limb's first body swings wider than its next, and the trunk is stiffest
            Assert.That(joints, Does.Contain(RagdollJoint.LimbRoot));
            Assert.That(joints, Does.Contain(RagdollJoint.LimbMiddle));
            foreach (var body in plan.Bodies)
                if (body.Joint == RagdollJoint.Trunk) Assert.That(body.Swing, Is.LessThan(plan.Bodies.Where(o => o.Joint == RagdollJoint.LimbRoot).Min(o => o.Swing)));
            // the bones at their parent's place and the fingers ride on another bone's body
            Assert.That(plan.BodyOf[2], Is.EqualTo(plan.BodyOf[1]), "a bone at its parent's place");
            int finger = k.Names.IndexOf("finger");
            Assert.That(plan.Bodies.Any(b => b.Lead == finger), Is.False, "a finger is no body of its own");
        }

        [Test]
        public void PlanTakesAtMostItsLimit()
        {
            var k = Humanoid();
            var plan = RagdollPlan.Build(k.Parents.ToArray(), k.Bind, k.Skin, 18f, new RagdollPlan.Options { MaxBodies = 6 });
            Assert.That(plan.Bodies.Length, Is.LessThanOrEqualTo(6));
            Assert.That(plan.BodyOf.All(b => b >= 0 && b < plan.Bodies.Length));
        }

        // ---- the rig: built on bones, falls and rests on a floor ----------------------------------------------------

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

        private static List<Transform> Bones(Skeleton k, Transform under, Scene scene)
        {
            var bones = new List<Transform>();
            for (int i = 0; i < k.Names.Count; i++)
            {
                var go = new GameObject(k.Names[i]);
                if (k.Parents[i] < 0) { go.transform.SetParent(under, false); scene.Owned.Add(go); }
                else go.transform.SetParent(bones[k.Parents[i]], false);
                go.transform.localPosition = k.Places[i] - (k.Parents[i] < 0 ? Vector3.zero : k.Places[k.Parents[i]]);
                bones.Add(go.transform);
            }
            return bones;
        }

        [Test]
        public void RigHasABodyPerPlanBodyAndLimitedJoints()
        {
            using var scene = new Scene();
            var k = Humanoid();
            var plan = RagdollPlan.Build(k.Parents.ToArray(), k.Bind, k.Skin, 18f);
            var holder = new GameObject("holder"); scene.Owned.Add(holder);
            var bones = Bones(k, holder.transform, scene);
            var rig = new RagdollRig(plan, bones, holder.transform, false, 70);
            Assert.That(rig.Parts.Length, Is.EqualTo(plan.Bodies.Length));
            Assert.That(rig.Size, Is.EqualTo(18f).Within(.5f));
            int joints = 0;
            for (int b = 0; b < rig.Parts.Length; b++)
            {
                var joint = rig.Parts[b].Joint;
                if (plan.Bodies[b].Parent < 0) { Assert.That(joint, Is.Null); continue; }
                joints++;
                Assert.That(joint!.connectedBody, Is.SameAs(rig.Parts[plan.Bodies[b].Parent].Body));
                Assert.That(joint.angularYLimit.limit, Is.EqualTo(plan.Bodies[b].Swing));
                Assert.That(joint.highAngularXLimit.limit, Is.EqualTo(plan.Bodies[b].Twist));
                Assert.That(joint.xMotion, Is.EqualTo(ConfigurableJointMotion.Locked));
                Assert.That(joint.angularXMotion, Is.EqualTo(ConfigurableJointMotion.Limited));
            }
            Assert.That(joints, Is.EqualTo(plan.Bodies.Length - 1));
            // the build leaves the bones as they were
            for (int i = 0; i < bones.Count; i++)
                Assert.That((bones[i].position - k.Places[i]).magnitude, Is.LessThan(1e-3f), $"bone {i}");
        }

        [Test]
        public void ARigFallsAndComesToRestOnTheFloorWithoutStretching()
        {
            using var scene = new Scene();
            var k = Humanoid();
            var plan = RagdollPlan.Build(k.Parents.ToArray(), k.Bind, k.Skin, 18f);
            var holder = new GameObject("holder"); scene.Owned.Add(holder);
            holder.transform.position = new Vector3(0, 6, 0);
            holder.transform.rotation = Quaternion.Euler(0, 30, 12);
            var floor = new GameObject("floor"); scene.Owned.Add(floor);
            var box = floor.AddComponent<BoxCollider>(); box.size = new Vector3(400, 10, 400); box.center = new Vector3(0, -5, 0);
            var bones = Bones(k, holder.transform, scene);
            // arms down, as a fighter stands: the joints are made in this pose
            foreach (var arm in bones.Where(b => b.name == "arm")) arm.localRotation = Quaternion.Euler(0, 0, arm.localPosition.x < 0 ? 80 : -80);
            var rig = new RagdollRig(plan, bones, holder.transform, false, 70);
            var before = new Vector3[plan.Bodies.Length]; var turn = new Quaternion[plan.Bodies.Length];
            rig.Sample(before, turn);
            rig.Pose(before, turn, 1f / 30, 50);
            Physics.SyncTransforms();
            float most = 0;
            for (int step = 0; step < 60 * 4; step++)
            {
                Physics.Simulate(RagdollClock.Step);
                if (step % 2 == 1) rig.Stepped();
                most = Mathf.Max(most, rig.Stretch());
            }
            rig.Write(1);
            Assert.That(rig.Lowest(), Is.InRange(-1.5f, 1.5f), "the lowest point on the floor");
            Assert.That(rig.Hips(1).y, Is.InRange(.2f, 6f), "the hips down, above the floor");
            Assert.That(rig.Fastest(), Is.LessThan(4f), "at rest: " + string.Join(", ", rig.Parts.Select((p, b) =>
                $"body {b} ({p.Lead.name}) {p.Body.linearVelocity.magnitude:F1} u/s {p.Body.angularVelocity.magnitude:F1} rad/s at {p.Body.position:F1}")));
            Assert.That(most, Is.LessThan(1.5f), "no joint pulled apart");
            var drift = rig.Hips(1); drift.y = 0;
            Assert.That(drift.magnitude, Is.LessThan(20f), "it fell where it stood");
            // the bones follow the bodies: each body's capsule bone is where its body is
            for (int b = 0; b < rig.Parts.Length; b++)
            {
                var part = rig.Parts[b];
                var at = part.Fit.TransformPoint(part.Centre);
                Assert.That((at - part.Body.position).magnitude, Is.LessThan(.5f), $"body {b}");
            }
            rig.Destroy();
        }

        // ---- lane B345: the joints about the rest pose (a body that falls curled unfolds) ---------------------------

        /// <summary>
        /// The humanoid bent the way a low-HP kneel bends it (FFX-2 Rikku's and Yuna's weak pose, or a hit): the spine and
        /// chest folded forward, the head down, the thighs up, the knees and elbows bent. Returns each bone's local rest
        /// (the straight humanoid, as <c>BoneDriver</c> keeps it) taken before the bend.
        /// </summary>
        private static List<Matrix4x4> Curl(List<Transform> bones)
        {
            var rest = new List<Matrix4x4>(bones.Count);
            foreach (var t in bones) rest.Add(Matrix4x4.TRS(t.localPosition, t.localRotation, t.localScale));
            foreach (var t in bones)
            {
                float side = t.localPosition.x < 0 ? -1 : 1;
                switch (t.name)
                {
                    case "spine": t.localRotation = Quaternion.Euler(55, 0, 0); break;
                    case "chest": t.localRotation = Quaternion.Euler(50, 0, 0); break;
                    case "neck": t.localRotation = Quaternion.Euler(30, 0, 0); break;
                    case "thigh": t.localRotation = Quaternion.Euler(-100, 0, 0); break;
                    case "shin": t.localRotation = Quaternion.Euler(120, 0, 0); break;
                    case "arm": t.localRotation = Quaternion.Euler(0, 0, side < 0 ? 80 : -80); break;
                    case "forearm": t.localRotation = Quaternion.Euler(0, side < 0 ? 100 : -100, 0); break;
                }
            }
            return rest;
        }

        /// <summary>
        /// The curled humanoid let go and left for <paramref name="seconds"/>: its bend and spread then. On a floor (gravity
        /// and contacts) or adrift (no gravity, no floor: only the joints themselves can unfold it).
        /// </summary>
        private static (float Over, string Worst, float Mean, float Spread, float Stretch, float Fastest, float Lowest, bool FromRest) CurledFall(bool legacy, float seconds,
            bool floored = true)
        {
            bool was = RagdollRig.LegacyFallRest;
            RagdollRig.LegacyFallRest = legacy;
            try
            {
                using var scene = new Scene();
                var k = Humanoid();
                var plan = RagdollPlan.Build(k.Parents.ToArray(), k.Bind, k.Skin, 18f);
                var holder = new GameObject("holder"); scene.Owned.Add(holder);
                holder.transform.position = new Vector3(0, 2, 0);
                if (floored)
                {
                    var floor = new GameObject("floor"); scene.Owned.Add(floor);
                    var box = floor.AddComponent<BoxCollider>(); box.size = new Vector3(400, 10, 400); box.center = new Vector3(0, -5, 0);
                }
                var bones = Bones(k, holder.transform, scene);
                var rest = Curl(bones);
                var rig = new RagdollRig(plan, bones, holder.transform, false, 70, null, rest);
                if (!floored) foreach (var part in rig.Parts) if (part.Body != null) part.Body.useGravity = false;
                var before = new Vector3[plan.Bodies.Length]; var turn = new Quaternion[plan.Bodies.Length];
                rig.Sample(before, turn);
                rig.Pose(before, turn, 1f / 30, 50);
                Physics.SyncTransforms();
                float most = 0;
                for (int step = 0; step < (int)(60 * seconds); step++)
                {
                    rig.Ease(RagdollClock.Step);
                    Physics.Simulate(RagdollClock.Step);
                    if (step % 2 == 1) rig.Stepped();
                    most = Mathf.Max(most, rig.Stretch());
                }
                rig.Bend(out float mean, out _, out _);
                float over = rig.Over(out int worst);
                var r = (over, rig.PartName(worst), mean, rig.Spread(), most, rig.Fastest(), rig.Lowest(), rig.FromRest);
                rig.Destroy();
                return r;
            }
            finally { RagdollRig.LegacyFallRest = was; }
        }

        [Test]
        public void ABodyThatFallsCurledUnfoldsTowardsItsRestPose()
        {
            // lane B345 (owner, build 171: "rikku's ragdoll when she's on low health stays curled up ... like she has rigor
            // mortis"): the joints were made about the pose the body fell in, so a low-HP kneel became every joint's rest
            // and the trunk's 18° kept it folded for good. Made about the rest pose, its limits eased from the fall's, the
            // body unfolds: the trunk within its limit of the rest pose, the body lying about as long as it stands
            var now = CurledFall(false, 5f);
            Debug.Log($"B345 curled fall, joints about the rest pose: most past its limits {now.Over:F1}° ({now.Worst}), mean bend {now.Mean:F1}°, spread {now.Spread:F2}, "
                + $"stretch {now.Stretch:F2}, fastest {now.Fastest:F2}, lowest {now.Lowest:F2}");
            Assert.That(now.FromRest, Is.True, "the joints were made about the rest pose");
            Assert.That(now.Over, Is.LessThan(8f), $"every joint unfolded to within its limits of the rest pose (the solver's give; worst {now.Worst})");
            Assert.That(now.Spread, Is.GreaterThan(.55f), "it lies out, not balled up (knees and elbows stay at their limits)");
            Assert.That(now.Stretch, Is.LessThan(1.5f), "no joint pulled apart as it unfolded");
            Assert.That(now.Fastest, Is.LessThan(4f), "at rest");
            Assert.That(now.Lowest, Is.InRange(-1.5f, 1.5f), "on the floor");
        }

        [Test]
        public void JointsMadeAboutTheFallPoseKeepACurledBodyCurled()
        {
            // the cause, kept as a check, with nothing but the joints to act (no gravity, no floor): made about the fall
            // pose (--ragdoll-rest=fall, the build before B345) the curl is every joint's rest and it stays folded; made
            // about the rest pose the eased limits unfold it. On a floor the contacts flatten both partly, so the floor
            // alone can't tell them apart (the self-check's census measures both in the game)
            var legacy = CurledFall(true, 4f, floored: false);
            var now = CurledFall(false, 4f, floored: false);
            Debug.Log($"B345 curled body adrift, joints about the fall pose: most past its limits {legacy.Over:F1}° ({legacy.Worst}), spread {legacy.Spread:F2}; "
                + $"about the rest pose: {now.Over:F1}° ({now.Worst}), {now.Spread:F2} (stretch {now.Stretch:F2})");
            Assert.That(legacy.FromRest, Is.False);
            Assert.That(legacy.Over, Is.GreaterThan(30f), $"about the fall pose the curl stays, well past the joints' limits ({legacy.Worst})");
            Assert.That(now.Over, Is.LessThan(8f), $"about the rest pose every joint unfolds to within its limits ({now.Worst})");
            Assert.That(now.Spread, Is.GreaterThan(legacy.Spread), "and it lies longer");
            Assert.That(now.Stretch, Is.LessThan(1.5f), "no joint pulled apart as it unfolded");
        }

        [Test]
        public void TheFallPoseNeverStartsOutsideAJointsLimits()
        {
            // the curled pose is past the plan's limits about the rest pose: they start wide enough to hold it (no snap at the
            // fall) and narrow to the plan's over the ease time
            using var scene = new Scene();
            var k = Humanoid();
            var plan = RagdollPlan.Build(k.Parents.ToArray(), k.Bind, k.Skin, 18f);
            var holder = new GameObject("holder"); scene.Owned.Add(holder);
            var bones = Bones(k, holder.transform, scene);
            var rest = Curl(bones);
            var rig = new RagdollRig(plan, bones, holder.transform, false, 70, null, rest);
            Assert.That(rig.FromRest && rig.Easing, Is.True, "a curled fall eases its limits");
            rig.Bend(out _, out _, out float bentMost);
            int widened = 0;
            for (int b = 0; b < rig.Parts.Length; b++)
            {
                var joint = rig.Parts[b].Joint;
                if (joint == null) continue;
                var delta = Quaternion.Inverse(rig.Parts[b].RestTurn)
                    * (Quaternion.Inverse(rig.Parts[plan.Bodies[b].Parent].Body.rotation) * rig.Parts[b].Body.rotation);
                RagdollRig.SwingTwist(delta, joint.axis, out float swing, out float twist);
                Assert.That(joint.angularYLimit.limit, Is.GreaterThanOrEqualTo(Mathf.Min(swing, 177f) - 1e-3f), $"body {b}: swing holds the fall's {swing:F0}°");
                Assert.That(joint.highAngularXLimit.limit, Is.GreaterThanOrEqualTo(Mathf.Min(twist, 177f) - 1e-3f), $"body {b}: twist holds the fall's {twist:F0}°");
                if (joint.angularYLimit.limit > plan.Bodies[b].Swing + 1e-3f || joint.highAngularXLimit.limit > plan.Bodies[b].Twist + 1e-3f) widened++;
            }
            Assert.That(widened, Is.GreaterThan(0), $"some joint widened (bent at most {bentMost:F0}°)");
            // the bones were left as they were drawn
            Assert.That(bones.First(t => t.name == "spine").localRotation.eulerAngles.x, Is.EqualTo(55f).Within(.01f));
            for (int i = 0; i < 80; i++) rig.Ease(RagdollClock.Step);
            Assert.That(rig.Easing, Is.False);
            for (int b = 0; b < rig.Parts.Length; b++)
                if (rig.Parts[b].Joint is { } j)
                {
                    Assert.That(j.angularYLimit.limit, Is.EqualTo(plan.Bodies[b].Swing).Within(1e-3f), $"body {b} swing back to the plan's");
                    Assert.That(j.highAngularXLimit.limit, Is.EqualTo(plan.Bodies[b].Twist).Within(1e-3f), $"body {b} twist back to the plan's");
                }
            rig.Destroy();
        }

        [Test]
        public void AStraightFallAboutTheRestPoseEasesNothing()
        {
            using var scene = new Scene();
            var k = Humanoid();
            var plan = RagdollPlan.Build(k.Parents.ToArray(), k.Bind, k.Skin, 18f);
            var holder = new GameObject("holder"); scene.Owned.Add(holder);
            var bones = Bones(k, holder.transform, scene);
            var rest = new List<Matrix4x4>();
            foreach (var t in bones) rest.Add(Matrix4x4.TRS(t.localPosition, t.localRotation, t.localScale));
            var rig = new RagdollRig(plan, bones, holder.transform, false, 70, null, rest);
            Assert.That(rig.FromRest, Is.True);
            Assert.That(rig.Easing, Is.False, "no joint is past its limits at the rest pose");
            rig.Bend(out float mean, out _, out float most);
            Assert.That(most, Is.LessThan(.5f), "at the rest pose no joint is bent");
            Assert.That(rig.Spread(), Is.EqualTo(1f).Within(.01f));
            rig.Destroy();
        }

        // ---- lane B345: under water --------------------------------------------------------------------------------

        [Test]
        public void TheMediumComesFromTheBattlesOwnUnderwaterFlag()
        {
            // the battle's own flag (FXBV header byte 50, bit 1: MsBattleWater), the one the underwater look reads; never a room list
            Assert.That(RagdollMedium.For(-1).Water, Is.False, "an older library without the bits: air");
            Assert.That(RagdollMedium.For(0).Water, Is.False, "a dry battle");
            Assert.That(RagdollMedium.For(FFXU.Runtime.UI.Battle.BattleView.WaterBattle).Water, Is.True, "an underwater battle");
            Assert.That(RagdollMedium.For(FFXU.Runtime.UI.Battle.BattleView.WaterBattle | FFXU.Runtime.UI.Battle.BattleView.WaterMap).Water, Is.True);
            Assert.That(RagdollMedium.For(FFXU.Runtime.UI.Battle.BattleView.WaterField).Water, Is.False, "the field's water bit alone is no underwater battle");
            Assert.That(RagdollMedium.For(FFXU.Runtime.UI.Battle.BattleView.WaterEvent | FFXU.Runtime.UI.Battle.BattleView.WaterMap).Water, Is.False);
            Assert.That(RagdollMedium.For(0, "water").Water, Is.True, "--ragdoll-medium=water");
            Assert.That(RagdollMedium.For(FFXU.Runtime.UI.Battle.BattleView.WaterBattle, "air").Water, Is.False, "--ragdoll-medium=air");
            Assert.That(RagdollMedium.For(FFXU.Runtime.UI.Battle.BattleView.WaterBattle, "auto").Water, Is.True, "anything else: the flag");
            // under water: much more drag, almost no weight, a drift that fades out, a hover height off the floor
            var air = RagdollMedium.Air; var water = RagdollMedium.Under;
            Assert.That(water.LinearDamping, Is.GreaterThan(3 * air.LinearDamping));
            Assert.That(water.AngularDamping, Is.GreaterThan(air.AngularDamping));
            Assert.That(water.Weight, Is.InRange(0f, .1f), "near-neutral buoyancy");
            Assert.That(water.Hover, Is.InRange(.4f, 1.2f), "the hips float about a body's height off the floor");
            Assert.That(water.Fade(0), Is.EqualTo(1f));
            Assert.That(water.Fade(water.Settle), Is.EqualTo(0f), "the drift is gone once settled");
            Assert.That(water.Settle, Is.LessThan(15f), "it settles well before a battle ends");
            Assert.That(air.Lift(0, 0, 18, 0, RagdollDirector.Gravity), Is.EqualTo(0f), "air adds nothing to gravity");
        }

        /// <summary>The straight humanoid let go at <paramref name="height"/> through <paramref name="medium"/>, the director's float applied each step.</summary>
        private static (float Hips, float Lowest, float Fastest, float Drift, float LowestEver, float HighestEver) Floated(in RagdollMedium medium, float height,
            float seconds, int seed = 0) => Floated(medium, height, seconds, out _, seed);

        /// <summary>
        /// Lane B462: as above, with how the body moved over the last 4 s (<paramref name="late"/>): the way its hips went
        /// (summed), the most they were from where they were 4 s before the end, the most its trunk turned from then (degrees),
        /// the most any part's speed changed in one step (units/s), and whether any part slept at the end.
        /// </summary>
        private static (float Hips, float Lowest, float Fastest, float Drift, float LowestEver, float HighestEver) Floated(in RagdollMedium medium, float height,
            float seconds, out (float Path, float Away, float Turned, float Jolt, bool Asleep) late, int seed = 0, RagdollWaves? waves = null,
            Func<int, Vector3>? hit = null)
        {
            using var scene = new Scene();
            var k = Humanoid();
            var plan = RagdollPlan.Build(k.Parents.ToArray(), k.Bind, k.Skin, 18f);
            var holder = new GameObject("holder"); scene.Owned.Add(holder);
            holder.transform.position = new Vector3(0, height, 0);
            holder.transform.rotation = Quaternion.Euler(0, 30, 80);
            var floor = new GameObject("floor"); scene.Owned.Add(floor);
            var box = floor.AddComponent<BoxCollider>(); box.size = new Vector3(400, 10, 400); box.center = new Vector3(0, -5, 0);
            var bones = Bones(k, holder.transform, scene);
            var rest = new List<Matrix4x4>();
            foreach (var t in bones) rest.Add(Matrix4x4.TRS(t.localPosition, t.localRotation, t.localScale));
            var rig = new RagdollRig(plan, bones, holder.transform, false, 70, null, rest);
            rig.SetMedium(medium);
            var before = new Vector3[plan.Bodies.Length]; var turn = new Quaternion[plan.Bodies.Length];
            rig.Sample(before, turn);
            rig.Pose(before, turn, 1f / 30, 50);
            Physics.SyncTransforms();
            var body = new RagdollBody { Battler = seed, Rig = rig };
            var start = rig.Hips(1); start.y = 0;
            float lowestEver = float.MaxValue, highestEver = float.MinValue;
            int steps = (int)(60 * seconds), lateFrom = steps - 240;
            float path = 0, away = 0, turned = 0, jolt = 0;
            Vector3 lateStart = default, lastHips = default;
            var lateTurn = Quaternion.identity;
            var lastSpeed = new float[rig.Parts.Length];
            double time = 0;
            for (int step = 0; step < steps; step++)
            {
                body.Age += RagdollClock.Step;
                time += RagdollClock.Step;
                rig.Ease(RagdollClock.Step);
                if (hit != null && hit(step) is var at && at.x != float.MaxValue) waves?.Add(at, 90f, 20f, time);
                if (medium.Water) RagdollDirector.Float(body, rig, medium, rig.Parts[0].Body.position.y, -1, waves, time);
                Physics.Simulate(RagdollClock.Step);
                if (step % 2 == 1) rig.Stepped();
                if (step > 60) { lowestEver = Mathf.Min(lowestEver, rig.Lowest()); highestEver = Mathf.Max(highestEver, rig.Parts[0].Body.position.y); }
                var hipsNow = rig.Parts[0].Body.position; var turnNow = rig.Parts[0].Body.rotation;
                if (step == lateFrom) { lateStart = hipsNow; lateTurn = turnNow; }
                if (step > lateFrom)
                {
                    path += (hipsNow - lastHips).magnitude;
                    away = Mathf.Max(away, (hipsNow - lateStart).magnitude);
                    // the most it turned from where it was (Quaternion.Angle reads a step's tiny turn as 0)
                    turned = Mathf.Max(turned, Quaternion.Angle(lateTurn, turnNow));
                    for (int b = 0; b < rig.Parts.Length; b++)
                        jolt = Mathf.Max(jolt, Mathf.Abs(rig.Parts[b].Body.linearVelocity.magnitude - lastSpeed[b]));
                }
                lastHips = hipsNow;
                for (int b = 0; b < rig.Parts.Length; b++) lastSpeed[b] = rig.Parts[b].Body.linearVelocity.magnitude;
            }
            bool asleep = false;
            foreach (var part in rig.Parts) asleep |= part.Body.IsSleeping();
            late = (path, away, turned, jolt, asleep);
            rig.Stepped(); rig.Stepped();
            var end = rig.Hips(1); var flat = end; flat.y = 0;
            var r = (end.y, rig.Lowest(), rig.Fastest(), (flat - start).magnitude, lowestEver, highestEver);
            rig.Destroy();
            return r;
        }

        [Test]
        public void UnderWaterABodyFloatsAndKeepsSwayingInTheCurrentInsteadOfFallingToTheFloor()
        {
            // lane B345 (owner, build 168: "underwater ragdolls should like float around kinda like they're in space");
            // lane B462 (owner, build 206: "they just float there static"): long after the fall's drift has faded, the
            // water's current still sways and turns it, smoothly, and never carries it off
            float size = 18;
            var water = Floated(RagdollMedium.Under, 6, 30f, out var late);
            var air = Floated(RagdollMedium.Air, 6, 4f);
            Debug.Log($"B462 under water: hips {water.Hips:F1} above the floor, lowest {water.Lowest:F1} (lowest after the first second {water.LowestEver:F1}, "
                + $"hips at most {water.HighestEver:F1}), fastest {water.Fastest:F2}, drifted {water.Drift:F1}; last 4 s: hips went {late.Path:F2}, "
                + $"at most {late.Away:F2} from where they were, trunk turned {late.Turned:F1}°, most speed change a step {late.Jolt:F3}, asleep {late.Asleep}; "
                + $"in air: hips {air.Hips:F1}, lowest {air.Lowest:F1}");
            Assert.That(air.Lowest, Is.InRange(-1.5f, 1.5f), "in air it lies on the floor");
            Assert.That(water.Lowest, Is.GreaterThan(1.5f), "under water it hangs off the floor");
            float rest = RagdollMedium.Under.RestHeight(size, 0, RagdollDirector.Gravity);
            Assert.That(water.Hips, Is.EqualTo(rest).Within(.25f * size), "about the height the spring and what is left of its weight hold it at");
            Assert.That(water.HighestEver, Is.LessThan(1.6f * size), "never floats up out of the battle");
            Assert.That(water.Drift, Is.LessThan(.75f * size), "it stays near where it fell");
            Assert.That(late.Asleep, Is.False, "it never sleeps in the water");
            Assert.That(late.Path, Is.GreaterThan(.1f * size), "21 s after the drift faded, the current still moves it");
            Assert.That(late.Turned, Is.GreaterThan(8f), "and turns it");
            Assert.That(late.Away, Is.LessThan(.5f * size), "a sway, not a journey");
            Assert.That(water.Fastest, Is.LessThan(.4f * size), "slowly");
            Assert.That(late.Jolt, Is.LessThan(.05f * size), "smoothly: no jump in any part's speed from one step to the next");
        }

        [Test]
        public void TheCurrentIsTheFlorasFieldSmoothAndBoundedAndAirHasNone()
        {
            // lane B462: the same numbers as FoliageCurrentOffset in Foliage.hlsl (seed's phase aside): at t = 0 and the
            // origin, swell x = sin(warpX)*.76 + sin(ph)*.28 + ripple
            double t = 0;
            var at = Vector3.zero;
            float warpX = Mathf.Sin(Mathf.Cos(0) * 1.1f) * 1.15f, warpZ = Mathf.Cos(Mathf.Sin(0) * 1.1f) * 1.15f;
            var flow = RagdollCurrent.Flow(at, t, 0);
            float ripple = 0;
            Assert.That(flow.x, Is.EqualTo(Mathf.Sin(warpX) * .76f + ripple).Within(1e-4f));
            Assert.That(flow.z, Is.EqualTo(Mathf.Sin(warpZ) * .76f + Mathf.Sin(1.1f) * .28f).Within(1e-4f));
            // bounded and smooth over its whole clock (wrapped at 1024 s: no jump at the wrap), wherever the body is
            float most = 0, step = 0;
            var rng = new System.Random(7);
            for (int i = 0; i < 4000; i++)
            {
                var p = new Vector3((float)rng.NextDouble() * 400 - 200, 0, (float)rng.NextDouble() * 400 - 200);
                double c = rng.NextDouble() * RagdollCurrent.Wrap;
                var f = RagdollCurrent.Flow(p, c, i % 3);
                most = Mathf.Max(most, Mathf.Max(Mathf.Abs(f.x), Mathf.Abs(f.z)));
                step = Mathf.Max(step, (RagdollCurrent.Flow(p, c + 1 / 60.0, i % 3) - f).magnitude);
            }
            Assert.That(most, Is.LessThanOrEqualTo(1.25f));
            // the field's quickest change (every term at its steepest at once) is about 1.6 a second: .027 a step
            Assert.That(step, Is.LessThan(.035f), "a step of the clock moves it little");
            var wrapA = RagdollCurrent.Flow(at, RagdollCurrent.Wrap - 1 / 120.0, 1);
            var wrapB = RagdollCurrent.Flow(at, 1 / 120.0, 1);
            Assert.That((wrapA - wrapB).magnitude, Is.LessThan(.02f), "seamless across the clock's wrap");
            // bodies afloat together sway apart, not in lockstep
            Assert.That((RagdollCurrent.Flow(at, 100, 0) - RagdollCurrent.Flow(at, 100, 1)).magnitude, Is.GreaterThan(1e-3f));
            // air: no current, no tether
            Assert.That(RagdollMedium.Air.Current(at, 100, 0, 18).Push, Is.EqualTo(Vector3.zero));
            Assert.That(RagdollMedium.Air.Tie(new Vector3(50, 0, 0), 18), Is.EqualTo(Vector3.zero));
            // the tether: nothing within half a body, then back towards where it floats
            Assert.That(RagdollMedium.Under.Tie(new Vector3(8, 3, 0), 18), Is.EqualTo(Vector3.zero));
            Assert.That(RagdollMedium.Under.Tie(new Vector3(20, 0, 0), 18).x, Is.LessThan(0));
        }

        [Test]
        public void OnLandAHitIsAKickAtOnceAsBeforeAndOnlyABodyInWaterMakesItAWave()
        {
            // B462 review: land is unchanged: with every limp body in air, Blast kicks at once (no wave), and air carries
            // no current, turn or tether, so Float (only ever called for water) has nothing to add there either
            using var scene = new Scene();
            RagdollBody Made(in RagdollMedium medium)
            {
                var k = Humanoid();
                var plan = RagdollPlan.Build(k.Parents.ToArray(), k.Bind, k.Skin, 18f);
                var holder = new GameObject("holder"); scene.Owned.Add(holder);
                var rig = new RagdollRig(plan, Bones(k, holder.transform, scene), holder.transform, false, 70);
                rig.SetMedium(medium);
                return new RagdollBody { Rig = rig };
            }
            var dry = new List<RagdollBody> { Made(RagdollMedium.Air), Made(RagdollMedium.Air) };
            Assert.That(RagdollDirector.Travels(dry), Is.False, "on land a hit is a kick at once, as before");
            Assert.That(RagdollDirector.Travels(new List<RagdollBody>()), Is.False);
            var wet = Made(RagdollMedium.Under);
            dry.Add(wet);
            Assert.That(RagdollDirector.Travels(dry), Is.True, "a body in water: the push travels as a wave");
            wet.Returning = true;
            Assert.That(RagdollDirector.Travels(dry), Is.False, "a body standing up again is not lying in the water");
            var air = RagdollMedium.Air;
            Assert.That((air.Water, air.Flow, air.Turn, air.Tether), Is.EqualTo((false, 0f, 0f, 0f)), "air has no current");
        }

        [Test]
        public void ABigHitSendsAWaveThatReachesNearBodiesFirstAndFarOnesLater()
        {
            // lane B462: a disturbance travels: a body 20 units off feels it at 20/FrontSpeed s, one 60 off three times
            // later; each is pushed by about the hit's kick in all (less with distance), and a body out of reach not at all
            var waves = new RagdollWaves();
            waves.Add(Vector3.zero, 90, 20, 0);
            Assert.That(waves.Count, Is.EqualTo(1));
            float Arrival(Vector3 at)
            {
                for (int i = 0; i < 600; i++)
                    if (waves.Push(at, 0, i / 60.0, out _, out _).sqrMagnitude > 0) return i / 60f;
                return -1;
            }
            float near = Arrival(new Vector3(20, 0, 0)), far = Arrival(new Vector3(0, 0, 60));
            Assert.That(near, Is.EqualTo(20 / RagdollWaves.FrontSpeed).Within(.05f), "the near body when the front gets there");
            Assert.That(far, Is.EqualTo(60 / RagdollWaves.FrontSpeed).Within(.05f), "the far one later");
            Assert.That(Arrival(new Vector3(100, 0, 0)), Is.EqualTo(-1f), "out of reach: nothing");
            // the whole push a body gets is the kick (its level part, outward), less with distance
            Vector3 Total(Vector3 at)
            {
                var w = new RagdollWaves(); w.Add(Vector3.zero, 90, 20, 0);
                var sum = Vector3.zero;
                for (int i = 0; i < 1200; i++) sum += w.Push(at, 0, i / 60.0, out _, out _) / 60f;
                return sum;
            }
            var nearTotal = Total(new Vector3(20, 0, 0));
            float expected = 20 * (1 - .6f * 20 / 90f);
            Assert.That(nearTotal.magnitude, Is.EqualTo(expected).Within(.05f * expected));
            Assert.That(nearTotal.x, Is.GreaterThan(0), "outward");
            Assert.That(Total(new Vector3(60, 0, 0)).magnitude, Is.LessThan(nearTotal.magnitude), "less far away");
            // smooth: the pulse starts and ends at zero
            Assert.That(RagdollWaves.Pulse(0), Is.EqualTo(0)); Assert.That(RagdollWaves.Pulse(RagdollWaves.PulseSeconds), Is.EqualTo(0));
            // the oldest gives way once full; the body hit directly (already kicked) is passed over
            for (int i = 0; i < RagdollWaves.Most + 3; i++) waves.Add(Vector3.zero, 90, 20, 100);
            Assert.That(waves.Count, Is.EqualTo(RagdollWaves.Most));
            var skip = new RagdollWaves(); skip.Add(Vector3.zero, 90, 20, 0, skipSeed: 2);
            Assert.That(skip.Push(new Vector3(4, 0, 0), 2, 1.5 / 4, out _, out _), Is.EqualTo(Vector3.zero));
            Assert.That(skip.Push(new Vector3(4, 0, 0), 1, 1.5 / 4, out int reached, out _).sqrMagnitude, Is.GreaterThan(0));
            Assert.That(reached, Is.EqualTo(1));
            // a front ends once past its reach
            Assert.That(waves.Push(Vector3.zero, 0, 1000, out _, out _), Is.EqualTo(Vector3.zero));
            Assert.That(waves.Count, Is.EqualTo(0));
        }

        [Test]
        public void AFloatingBodyIsMovedByAWaveSmoothlyAndLaterTheFartherItIs()
        {
            // lane B462: in the physics: the wave from a hit 40 units away moves the body after the front arrives, no jolt
            var waves = new RagdollWaves();
            var water = Floated(RagdollMedium.Under, 6, 16f, out var late, 0, waves,
                step => step == 60 * 12 ? new Vector3(-40, 0, 0) : new Vector3(float.MaxValue, 0, 0));
            Debug.Log($"B462 wave: last 4 s hips went {late.Path:F2}, at most {late.Away:F2}, jolt {late.Jolt:F3}, drift {water.Drift:F1}");
            var calm = Floated(RagdollMedium.Under, 6, 16f, out var calmLate);
            Assert.That(late.Away, Is.GreaterThan(calmLate.Away + 2f), "the wave moved it further than the current alone");
            Assert.That(late.Jolt, Is.LessThan(.1f * 18), "smoothly");
            Assert.That(water.HighestEver, Is.LessThan(1.6f * 18), "and not out of the battle");
        }

        [Test]
        public void UnderWaterABodySettlesAtTheHeightItsWeightLeavesItWhateverItsSize()
        {
            // lane B345 review: the settled band is about where the body really rests (the spring's target less the droop
            // of its 4% weight, ~2.4 units), so a small model settles and sleeps too; once settled it stays so at the edge
            var w = RagdollMedium.Under; float g = RagdollDirector.Gravity;
            foreach (float size in new[] { 8f, 12f, 18f, 30f })
            {
                float rest = w.RestHeight(size, 0, g);
                Assert.That(w.Lift(rest, 0, size, 0, g), Is.EqualTo(0f).Within(1e-3f), $"size {size}: no net force where it rests");
                Assert.That(w.Settled(false, rest, 0, size, 0, g), Is.True, $"size {size}: settles where it rests");
                Assert.That(w.Settled(false, w.HoverHeight(size, 0) + .2f * size, 0, size, 0, g), Is.False, $"size {size}: not settled well off it");
                float edge = rest + .25f * size;
                Assert.That(w.Settled(false, edge, 0, size, 0, g), Is.False, $"size {size}: does not settle at the band's edge");
                Assert.That(w.Settled(true, edge, 0, size, 0, g), Is.True, $"size {size}: once settled, stays so at the edge");
                Assert.That(w.Settled(true, rest, .3f * size, size, 0, g), Is.False, $"size {size}: woken by a push");
            }
        }

        [Test]
        public void TheLowHpRuleSplitsATurnIntoSwingAndTwistAsTheJointLimitsIt()
        {
            // lane B345 review: a turn is measured as the joint limits it (twist about its axis, swing of the rest), so a
            // trunk 20° past its swing limit reads 20° past, not 20 less its twist limit
            var axis = Vector3.up;
            RagdollRig.SwingTwist(Quaternion.AngleAxis(50, Vector3.right), axis, out float swing, out float twist);
            Assert.That(swing, Is.EqualTo(50f).Within(.01f)); Assert.That(twist, Is.EqualTo(0f).Within(.01f));
            RagdollRig.SwingTwist(Quaternion.AngleAxis(70, axis), axis, out swing, out twist);
            Assert.That(swing, Is.EqualTo(0f).Within(.01f)); Assert.That(twist, Is.EqualTo(70f).Within(.01f));
            var both = Quaternion.AngleAxis(40, Vector3.forward) * Quaternion.AngleAxis(30, axis);
            RagdollRig.SwingTwist(both, axis, out swing, out twist);
            Assert.That(swing, Is.EqualTo(40f).Within(.01f)); Assert.That(twist, Is.EqualTo(30f).Within(.01f));
            // the negative of a quaternion is the same turn
            var neg = new Quaternion(-both.x, -both.y, -both.z, -both.w);
            RagdollRig.SwingTwist(neg, axis, out float s2, out float t2);
            Assert.That(s2, Is.EqualTo(40f).Within(.01f)); Assert.That(t2, Is.EqualTo(30f).Within(.01f));
        }

        [Test]
        public void BodiesUnderWaterFloatAtDifferentHeightsSoTheyNeverStack()
        {
            var size = 18f;
            // each body lying gets the smallest number free, whoever the fighters are (Tidus, Kimahri and Rikku are
            // battlers 0, 3 and 6: by battler they would all float at one height)
            var bodies = new List<RagdollBody>();
            for (int i = 0; i < 3; i++) bodies.Add(new RagdollBody { Battler = 3 * i, Seed = RagdollDirector.FreeSeed(bodies) });
            Assert.That(bodies.Select(x => x.Seed), Is.EqualTo(new[] { 0, 1, 2 }));
            bodies.RemoveAt(1);
            Assert.That(RagdollDirector.FreeSeed(bodies), Is.EqualTo(1), "a revived body's number goes to the next to fall");
            var heights = bodies.Select(x => RagdollMedium.Under.HoverHeight(size, x.Seed)).Append(RagdollMedium.Under.HoverHeight(size, 1)).ToArray();
            Assert.That(heights.Distinct().Count(), Is.EqualTo(3), "the three afloat at once at three heights");
            Assert.That(heights.Max() - heights.Min(), Is.GreaterThanOrEqualTo(.2f * size - 1e-3f), "a tenth of a body apart");
            Assert.That(RagdollMedium.Air.HoverHeight(size, 1), Is.EqualTo(0f));
            // the drift differs per body, and is smooth (no jump from one step to the next)
            var d0 = RagdollMedium.Under.DriftAt(3, 0); var d1 = RagdollMedium.Under.DriftAt(3, 1);
            Assert.That((d0 - d1).magnitude, Is.GreaterThan(1e-3f));
            Assert.That((RagdollMedium.Under.DriftAt(3 + RagdollClock.Step, 0) - d0).magnitude, Is.LessThan(.01f));
        }

        [Test]
        public void FloatingAndEasingAllocateNothing()
        {
            using var scene = new Scene();
            var k = Humanoid();
            var plan = RagdollPlan.Build(k.Parents.ToArray(), k.Bind, k.Skin, 18f);
            var holder = new GameObject("holder"); scene.Owned.Add(holder);
            holder.transform.position = new Vector3(0, 6, 0);
            var bones = Bones(k, holder.transform, scene);
            var rest = Curl(bones);
            var rig = new RagdollRig(plan, bones, holder.transform, false, 70, null, rest);
            rig.SetMedium(RagdollMedium.Under);
            var before = new Vector3[plan.Bodies.Length]; var turn = new Quaternion[plan.Bodies.Length];
            rig.Sample(before, turn);
            rig.Pose(before, turn, 1f / 30, 50);
            var body = new RagdollBody { Battler = 1, Rig = rig };
            var medium = RagdollMedium.Under;
            // warm once, then none
            rig.Ease(RagdollClock.Step); RagdollDirector.Float(body, rig, medium, 6);
            Allocations.None("easing the limits and floating, a step", () =>
            {
                body.Age += RagdollClock.Step;
                rig.Ease(RagdollClock.Step);
                RagdollDirector.Float(body, rig, medium, rig.Parts[0].Body.position.y);
                rig.Bend(out _, out _, out _);
            });
            rig.Destroy();
        }

        [Test]
        public void RestPoseAppliesAndRestoresBoneScaleForScaledAndMirroredBones()
        {
            // B345 review: RestPlaces must apply each bone's rest localScale and restore the fall pose's localScale.
            // A non-unit localScale in the fall pose (e.g. a squashed/scaled bone) must not corrupt RestSpread,
            // and a negative-determinant rest matrix (decomposed by StateView3D.Pose into Rotation * (-|S|)) must
            // apply its negative Scale too so child positions are not flipped upside down.
            using var scene = new Scene();
            var k = Humanoid();
            var plan = RagdollPlan.Build(k.Parents.ToArray(), k.Bind, k.Skin, 18f);

            var baseHolder = new GameObject("base"); scene.Owned.Add(baseHolder);
            var baseBones = Bones(k, baseHolder.transform, scene);
            var rest = new List<Matrix4x4>(baseBones.Count);
            foreach (var t in baseBones) rest.Add(Matrix4x4.TRS(t.localPosition, t.localRotation, t.localScale));
            var baseRig = new RagdollRig(plan, baseBones, baseHolder.transform, false, 70, null, rest);
            float expectedSpread = baseRig.RestSpread;
            baseRig.Destroy();

            // 1. Fall pose has scaled thighs and spine (while rest is unit scale): RestSpread must match the true rest
            // pose and the fall pose's localScale must be restored afterwards.
            var holder = new GameObject("scaled-fall"); scene.Owned.Add(holder);
            var bones = Bones(k, holder.transform, scene);
            var fallThighScale = new Vector3(1f, 0.25f, 1f);
            var fallSpineScale = new Vector3(1f, 0.25f, 1f);
            foreach (var t in bones.Where(t => t.name == "thigh")) t.localScale = fallThighScale;
            var spine = bones.First(t => t.name == "spine");
            spine.localScale = fallSpineScale;

            var rig = new RagdollRig(plan, bones, holder.transform, false, 70, null, rest);
            Assert.That(rig.FromRest, Is.True);
            Assert.That(rig.RestSpread, Is.EqualTo(expectedSpread).Within(1e-3f),
                "fall-pose localScale must not distort the rest pose's RestSpread");
            foreach (var t in bones.Where(t => t.name == "thigh"))
                Assert.That(t.localScale, Is.EqualTo(fallThighScale), "fall-pose thigh localScale restored");
            Assert.That(spine.localScale, Is.EqualTo(fallSpineScale), "fall-pose spine localScale restored");
            rig.Destroy();

            // 2. A single-axis mirrored rest matrix (-1, 1, 1) on spine: StateView3D.Pose decomposes it into a 180° X
            // rotation paired with scale (-1, -1, -1). Applying Rotation without Scale flips the upper body upside down
            // onto the hips and shrinks RestSpread; applying Scale keeps the upper body upright.
            var mirrorHolder = new GameObject("mirrored-rest"); scene.Owned.Add(mirrorHolder);
            var mirrorBones = Bones(k, mirrorHolder.transform, scene);
            int spineIdx = mirrorBones.FindIndex(t => t.name == "spine");
            var mirroredRest = new List<Matrix4x4>(rest);
            mirroredRest[spineIdx] = Matrix4x4.TRS(mirrorBones[spineIdx].localPosition, Quaternion.identity, new Vector3(-1f, 1f, 1f));
            var mirrorRig = new RagdollRig(plan, mirrorBones, mirrorHolder.transform, false, 70, null, mirroredRest);
            Assert.That(mirrorRig.FromRest, Is.True);
            Assert.That(mirrorRig.RestSpread, Is.EqualTo(expectedSpread).Within(0.1f),
                "mirrored rest matrix must keep its paired negative Scale during RestPlaces");
            Assert.That(mirrorBones[spineIdx].localScale, Is.EqualTo(Vector3.one), "original fall localScale restored");
            mirrorRig.Destroy();
        }

        [Test]
        public void WideningSplitsSwingAndTwistAndEasingWakesSleepingBodies()
        {
            // B345 review: Widen() must widen SwingFrom from the fall pose's swing and TwistFrom from its twist
            // independently (matching Over() and PhysX's ConfigurableJoint limits), rather than widening TwistFrom
            // by the full swing angle and allowing limbs/spine to corkscrew during the ease window. Easing must also
            // wake sleeping bodies so narrowing limits still unfold a body that settled gently early.
            using var scene = new Scene();
            var k = Humanoid();
            var plan = RagdollPlan.Build(k.Parents.ToArray(), k.Bind, k.Skin, 18f);
            var holder = new GameObject("holder"); scene.Owned.Add(holder);
            var bones = Bones(k, holder.transform, scene);
            var rest = new List<Matrix4x4>(bones.Count);
            foreach (var t in bones) rest.Add(Matrix4x4.TRS(t.localPosition, t.localRotation, t.localScale));

            // Bend a shin 100° at the knee (pure swing around X, ~0° twist about the vertical shin axis).
            int bentBody = Array.FindIndex(plan.Bodies, b => b.Parent >= 0 && bones[b.Lead].name == "shin");
            Assert.That(bentBody, Is.GreaterThan(0), "plan has a jointed shin body");
            bones[plan.Bodies[bentBody].Lead].localRotation = Quaternion.Euler(100f, 0f, 0f);
            var rig = new RagdollRig(plan, bones, holder.transform, false, 70, null, rest);
            Assert.That(rig.FromRest && rig.Easing, Is.True);
            var joint = rig.Parts[bentBody].Joint!;
            var bodyPlan = plan.Bodies[bentBody];
            Assert.That(joint.angularYLimit.limit, Is.GreaterThan(bodyPlan.Swing + 30f),
                "swing limit widened to hold the 100° knee bend");
            Assert.That(joint.highAngularXLimit.limit, Is.LessThanOrEqualTo(bodyPlan.Twist + 10f),
                $"pure swing bend must not widen twist limit (expected near {bodyPlan.Twist}°, got {joint.highAngularXLimit.limit:F1}°)");

            // Force every part to sleep mid-ease (adrift, no gravity) and verify Ease wakes them so limits unfold the rig.
            foreach (var part in rig.Parts) part.Body.useGravity = false;
            var before = new Vector3[plan.Bodies.Length]; var turn = new Quaternion[plan.Bodies.Length];
            rig.Sample(before, turn);
            rig.Pose(before, turn, 1f / 30, 50);
            Physics.SyncTransforms();
            for (int step = 0; step < 15; step++) { rig.Ease(RagdollClock.Step); Physics.Simulate(RagdollClock.Step); }
            foreach (var part in rig.Parts) { part.Body.linearVelocity = Vector3.zero; part.Body.angularVelocity = Vector3.zero; part.Body.Sleep(); }
            Assert.That(rig.Easing, Is.True, "still mid-ease when put to sleep");
            for (int step = 0; step < 60 * 3; step++) { rig.Ease(RagdollClock.Step); Physics.Simulate(RagdollClock.Step); }
            Assert.That(rig.Over(out int worst), Is.LessThan(10f), $"sleeping body woke and unfolded during ease (worst {rig.PartName(worst)})");
            rig.Destroy();
        }

        [Test]
        public void RestHeightStaysNonNegativeAndTwoUnderwaterBodiesSettleAndTearDownCleanly()
        {
            // B345 review: RestHeight must never go negative for small models (negative rest height is below the floor
            // and leaves Settled unreachable), and a second body dying while a first is settling must take a distinct
            // seed, stay finite, and leave no active bodies in PhysX when torn down awake.
            var w = RagdollMedium.Under; float g = RagdollDirector.Gravity;
            Assert.That(w.RestHeight(2f, 0, g), Is.GreaterThanOrEqualTo(0f), "small model rest height stays at or above the floor");

            using var scene = new Scene();
            var k = Humanoid();
            var plan = RagdollPlan.Build(k.Parents.ToArray(), k.Bind, k.Skin, 18f);
            var floor = new GameObject("floor"); scene.Owned.Add(floor);
            var box = floor.AddComponent<BoxCollider>(); box.size = new Vector3(400, 10, 400); box.center = new Vector3(0, -5, 0);

            RagdollBody Spawn(string name, Vector3 at, List<RagdollBody> active)
            {
                var holder = new GameObject(name); scene.Owned.Add(holder);
                holder.transform.position = at;
                var bones = Bones(k, holder.transform, scene);
                var rest = Curl(bones);
                var rig = new RagdollRig(plan, bones, holder.transform, false, 70, null, rest);
                rig.SetMedium(w);
                var before = new Vector3[plan.Bodies.Length]; var turn = new Quaternion[plan.Bodies.Length];
                rig.Sample(before, turn);
                rig.Pose(before, turn, 1f / 30, 50);
                Physics.SyncTransforms();
                return new RagdollBody { Battler = active.Count, Rig = rig, Floor = 0f, Seed = RagdollDirector.FreeSeed(active) };
            }

            var bodies = new List<RagdollBody>();
            var first = Spawn("first", new Vector3(-20, 6, 0), bodies);
            bodies.Add(first);
            // Step first body halfway through settle (4 s), then second body dies while first is still settling.
            for (int step = 0; step < 60 * 4; step++)
            {
                first.Age += RagdollClock.Step;
                first.Rig!.Ease(RagdollClock.Step);
                RagdollDirector.Float(first, first.Rig, w, first.Rig.Parts[0].Body.position.y - first.Floor);
                Physics.Simulate(RagdollClock.Step);
                Assert.That(first.Rig.Validate(), Is.True);
            }
            var second = Spawn("second", new Vector3(20, 6, 0), bodies);
            bodies.Add(second);
            Assert.That(second.Seed, Is.Not.EqualTo(first.Seed), "second body takes a distinct hover seed");
            for (int step = 0; step < 60 * 2; step++)
            {
                foreach (var b in bodies)
                {
                    b.Age += RagdollClock.Step;
                    b.Rig!.Ease(RagdollClock.Step);
                    RagdollDirector.Float(b, b.Rig, w, b.Rig.Parts[0].Body.position.y - b.Floor);
                }
                Physics.Simulate(RagdollClock.Step);
                foreach (var b in bodies) Assert.That(b.Rig!.Validate(), Is.True);
            }
            // Lowering the floor while a body is settled must drop its Floor, unsettle it, and wake its rigidbodies.
            first.Settled = true;
            foreach (var part in first.Rig!.Parts) part.Body.Sleep();
            RagdollDirector.LowerFloor(bodies, -4f);
            Assert.That(first.Floor, Is.EqualTo(-4f));
            Assert.That(first.Settled, Is.False, "lowering the floor unsettles a settled underwater body");
            Assert.That(first.Rig.Parts.Any(p => !p.Body.IsSleeping()), Is.True, "lowering the floor wakes the rig");

            // Battle/room end while both bodies are awake and drifting: teardown removes both from PhysX immediately.
            var firstPos = first.Rig!.Parts[0].Body.position;
            var secondPos = second.Rig!.Parts[0].Body.position;
            foreach (var b in bodies) { AllFinite(b.Rig!, "awake underwater teardown"); b.Rig!.Destroy(); b.Rig = null; }
            Physics.SyncTransforms();
            Assert.That(Physics.OverlapSphere(firstPos, 30f).All(c => c == box), Is.True, "first body removed from PhysX");
            Assert.That(Physics.OverlapSphere(secondPos, 30f).All(c => c == box), Is.True, "second body removed from PhysX");
        }

        // ---- time: physics on the game's clock ----------------------------------------------------------------------

        /// <summary>
        /// The steps over <paramref name="seconds"/> of real time while the game runs at <paramref name="speed"/>: the game's
        /// clock read once per update, the updates coming unevenly (10 to 30 a second, as on the real clock).
        /// </summary>
        private static long StepsOver(float seconds, double speed, bool paused) => StepsOver(seconds, speed, paused, out _);

        private static long StepsOver(float seconds, double speed, bool paused, out double ran)
        {
            var clock = new RagdollClock();
            var rng = new System.Random(3);
            double game = 100, real = 0;
            clock.Advance(game);
            while (real < seconds)
            {
                double gap = 1.0 / rng.Next(10, 31);
                real += gap;
                if (!paused) game += gap * speed;
                clock.Advance(game);
            }
            ran = game - 100;
            return clock.Steps;
        }

        [Test]
        public void PhysicsDoesNotStepWhilePausedAndGoesHalfAsFarAgainAtOneAndAHalf()
        {
            Assert.That(StepsOver(2, 1, true), Is.EqualTo(0), "paused");
            long normal = StepsOver(4, 1, false, out double ran), faster = StepsOver(4, 1.5, false, out double ranFaster);
            Assert.That(normal * RagdollClock.Step, Is.EqualTo(ran).Within(RagdollClock.Step), "a step of 1/60 s for each 1/60 s of game time, however the updates come");
            Assert.That(faster * RagdollClock.Step, Is.EqualTo(ranFaster).Within(RagdollClock.Step));
            Assert.That(ranFaster / ran, Is.EqualTo(1.5).Within(1e-6), "the game ran 1.5 times as far");
            Assert.That((double)faster / normal, Is.EqualTo(1.5).Within(.01), "and so did physics");
            // the fastest speed the settings offer: an update then carries up to 0.8 s at 10 a second, 0.27 s at 30
            long eight = StepsOver(4, 8, false, out double ranEight);
            Assert.That(eight * RagdollClock.Step, Is.EqualTo(ranEight).Within(RagdollClock.Step), "at ×8 physics keeps pace");
        }

        [Test]
        public void TheClockMakesUpForAHitchOnlySoFarAndForgetsABattle()
        {
            var clock = new RagdollClock();
            Assert.That(clock.Advance(50), Is.EqualTo(0), "the first reading runs nothing");
            Assert.That(clock.Advance(50 + 1 / 30.0), Is.EqualTo(2));
            Assert.That(clock.Advance(50 + 1 / 30.0 + 1 / 120.0), Is.EqualTo(0), "half a step is kept");
            Assert.That(clock.Advance(50 + 1 / 30.0 + 2 / 120.0), Is.EqualTo(1), "and made up");
            Assert.That(clock.Advance(60), Is.EqualTo(RagdollClock.MostSteps), "capped");
            Assert.That(clock.Advance(60 + 1 / 60.0), Is.EqualTo(1), "the rest of a hitch is dropped");
            clock.Reset();
            Assert.That(clock.Advance(5), Is.EqualTo(0), "a new battle");
        }

        [Test]
        public void StepsPutOffAfterAFallAreMadeUpNotDropped()
        {
            // at ×8 an update carries up to 0.8 s: the first frame after a fall runs two steps and puts off the rest
            // the game's clock moves in whole steps here (Step is a float: 0.5 s is not exactly 30 of them)
            const double step = RagdollClock.Step;
            var clock = new RagdollClock();
            double game = 100;
            clock.Advance(game);
            game += 30 * step;
            int first = clock.Advance(game);
            Assert.That(first, Is.EqualTo(30));
            clock.PutOff(first - 2);
            long ran = 2;
            for (int i = 0; i < 20; i++) { game += 6 * step; ran += clock.Advance(game); }
            Assert.That(ran, Is.EqualTo(30 + 20 * 6), "every step the game's time owed is run");
            Assert.That(clock.Steps, Is.EqualTo(30 + 20 * 6), "and counted once");
            // made up a few at a time: no frame carries the whole backlog
            clock.PutOff(28);
            Assert.That(clock.Advance(game + step), Is.EqualTo(1 + RagdollClock.MostMadeUp));
            clock.Reset();
            Assert.That(clock.Advance(5), Is.EqualTo(0));
            Assert.That(clock.Advance(5 + 1 / 60.0), Is.EqualTo(1), "a new battle forgets what was put off");
            // a clock that goes back (a reload) forgets them too
            clock.PutOff(20);
            Assert.That(clock.Advance(1), Is.EqualTo(0), "the clock went back");
            Assert.That(clock.Advance(1 + step), Is.EqualTo(1), "nothing put off is made up after it");
        }

        [Test]
        public void AWeaponHiddenAtTheFallIsTakenUpOnlyOnceTheGameShowsIt()
        {
            // at the fall: one the game shows is held by its grip as drawn; a hidden one's drawn place is stale, it waits
            Assert.That(RagdollWeapon.Decide(pending: false, shown: true, returning: false), Is.EqualTo(RagdollWeapon.Hold.Drawn));
            Assert.That(RagdollWeapon.Decide(pending: false, shown: false, returning: false), Is.EqualTo(RagdollWeapon.Hold.Wait));
            // while the body lies: it waits while hidden, and is taken into the lying hand by the game's own grip once shown
            Assert.That(RagdollWeapon.Decide(pending: true, shown: false, returning: false), Is.EqualTo(RagdollWeapon.Hold.Wait));
            Assert.That(RagdollWeapon.Decide(pending: true, shown: true, returning: false), Is.EqualTo(RagdollWeapon.Hold.GameGrip));
            // on the way back: it waits while hidden, and follows the body once shown (never left at the game's standing fighter)
            Assert.That(RagdollWeapon.Decide(pending: true, shown: false, returning: true), Is.EqualTo(RagdollWeapon.Hold.Wait));
            Assert.That(RagdollWeapon.Decide(pending: true, shown: true, returning: true), Is.EqualTo(RagdollWeapon.Hold.Follow));
        }

        [Test]
        public void AWeaponHiddenAtTheFallAndShownOnTheRevivalFollowsTheBodyAndIsJudgedAtTheHandBack()
        {
            // hidden at the fall: it waits, held by nothing, and the hand-back does not hand it over
            var w = new RagdollWeapon { Slot = 4, Model = "w066" };
            w.Pending = RagdollWeapon.Decide(pending: false, shown: false, returning: false) == RagdollWeapon.Hold.Wait;
            Assert.That(w.Pending && !w.HandedBack);
            // shown on the revival: it follows the body
            Assert.That(RagdollWeapon.Decide(pending: true, shown: true, returning: true), Is.EqualTo(RagdollWeapon.Hold.Follow));
            w.Pending = false; w.Following = true;
            Assert.That(w.HandedBack, "a weapon taken on the way back is handed back, and so judged");

            // where it is drawn on the way back: the game's placement moved by Δ (the body off the game's place), by the
            // body's weight. The game has the fighter at the origin facing +z; its weapon 0.5 to its right, 1 up.
            var gameFighterAt = Vector3.zero; var gameFighterTurn = Quaternion.identity;
            var gameWeaponAt = new Vector3(.5f, 1, 0); var gameWeaponTurn = Quaternion.Euler(0, 0, 90);
            // the body is drawn 20 units back and turned a quarter, getting up
            var bodyAt = new Vector3(0, 0, -20); var bodyTurn = Quaternion.Euler(0, 90, 0);
            var delta = RagdollPlacement.Delta(bodyAt, bodyTurn, gameFighterAt, gameFighterTurn);
            var hand = new Vector3(1, .3f, -19); var handTurn = Quaternion.Euler(10, 20, 30);
            // weight 1 (lying, rising): in the hand
            var (at1, turn1) = RagdollPlacement.Weapon(delta, gameWeaponAt, gameWeaponTurn, hand, handTurn, 1);
            Assert.That((at1 - hand).magnitude, Is.LessThan(1e-4f));
            Assert.That(Quaternion.Angle(turn1, handTurn), Is.LessThan(.01f));
            // weight 0: the game's placement of the weapon, carried with the body (it follows the drawn body, not the game's fighter)
            var (at0, turn0) = RagdollPlacement.Weapon(delta, gameWeaponAt, gameWeaponTurn, hand, handTurn, 0);
            Assert.That((at0 - (bodyAt + bodyTurn * gameWeaponAt)).magnitude, Is.LessThan(1e-4f));
            Assert.That(Quaternion.Angle(turn0, bodyTurn * gameWeaponTurn), Is.LessThan(.01f));
            Assert.That((at0 - gameWeaponAt).magnitude, Is.GreaterThan(15f), "not at the game's standing fighter while the body is elsewhere");
            // by the hand-back the body is on the game's place (Δ nothing) and the weight 0: exactly the game's placement
            var home = RagdollPlacement.Delta(gameFighterAt, gameFighterTurn, gameFighterAt, gameFighterTurn);
            var (atEnd, turnEnd) = RagdollPlacement.Weapon(home, gameWeaponAt, gameWeaponTurn, hand, handTurn, 0);
            Assert.That((atEnd - gameWeaponAt).magnitude, Is.LessThan(1e-4f));
            Assert.That(Quaternion.Angle(turnEnd, gameWeaponTurn), Is.LessThan(.01f));

            // the hand-back judges it with the others: with figures it passes; without (not measured) it fails by name
            var why = new System.Text.StringBuilder();
            var figures = new List<(string, float, float)> { ("w004", .23f, .10f), ("w066 (taken on the way back)", .12f, .05f) };
            Assert.That(WeaponVerdict.HandBack(figures, why), Is.True, why.ToString());
            figures[1] = ("w066 (taken on the way back)", -1, .05f);
            why.Clear();
            Assert.That(WeaponVerdict.HandBack(figures, why), Is.False);
            Assert.That(why.ToString(), Does.Contain("w066").And.Contain("not measured"));
        }

        [Test]
        public void AWeaponTheGameNeverShowsOnTheWayBackStaysInTheHandToTheEnd()
        {
            // it lay in the hand; the game hides it all the way back (its placement is stale: the game does not place a
            // hidden actor). The game's last placement of it is far off, the body's weight falls to 0 by the hand-back
            var gameFighterAt = Vector3.zero; var gameFighterTurn = Quaternion.identity;
            var staleAt = new Vector3(40, 0, 40); var staleTurn = Quaternion.Euler(0, 0, 90);
            var bodyAt = new Vector3(0, 0, -20); var bodyTurn = Quaternion.Euler(0, 90, 0);
            var delta = RagdollPlacement.Delta(bodyAt, bodyTurn, gameFighterAt, gameFighterTurn);
            var hand = new Vector3(1, .3f, -19); var handTurn = Quaternion.Euler(10, 20, 30);
            foreach (float bodyWeight in new[] { 1f, .6f, .2f, 0f })
            {
                float weight = RagdollPlacement.WeaponWeight(keptAsItLay: true, bodyWeight);
                var (at, turn) = RagdollPlacement.Weapon(delta, staleAt, staleTurn, hand, handTurn, weight);
                Assert.That((at - hand).magnitude, Is.LessThan(1e-4f), $"in the hand at the body's weight {bodyWeight}");
                Assert.That(Quaternion.Angle(turn, handTurn), Is.LessThan(.01f));
            }
            // one the game shows goes by the body's weight, as before
            Assert.That(RagdollPlacement.WeaponWeight(keptAsItLay: false, .3f), Is.EqualTo(.3f));

            // the verdict: its far end within the limit of where the hand holds it on the last frame; otherwise, or
            // without a figure, it fails by name
            var why = new System.Text.StringBuilder();
            Assert.That(WeaponVerdict.Kept(new List<(string, float)> { ("w004", .02f) }, why), Is.True, why.ToString());
            Assert.That(WeaponVerdict.Kept(new List<(string, float)>(), why), Is.True, "none kept as it lay");
            Assert.That(WeaponVerdict.Kept(new List<(string, float)> { ("w004", .02f), ("w066", 6f) }, why), Is.False, "slid off to a stale place");
            Assert.That(why.ToString(), Does.Contain("w066 left the hand").And.Not.Contain("w004"));
            why.Clear();
            Assert.That(WeaponVerdict.Kept(new List<(string, float)> { ("w004", -1) }, why), Is.False);
            Assert.That(why.ToString(), Does.Contain("w004 not measured"));
        }

        [Test]
        public void AWeaponVerdictFailsAWeaponWithoutAFigure()
        {
            var why = new System.Text.StringBuilder();
            // hand-back: a jump or a distance from the game's placement not measured (-1) fails, by name
            Assert.That(WeaponVerdict.HandBack(new List<(string, float, float)> { ("w004", -1, .1f) }, why), Is.False);
            Assert.That(why.ToString(), Does.Contain("w004 not measured"));
            why.Clear();
            Assert.That(WeaponVerdict.HandBack(new List<(string, float, float)> { ("w004", .2f, -1) }, why), Is.False);
            why.Clear();
            // and over a limit fails; within passes; no weapon passes
            Assert.That(WeaponVerdict.HandBack(new List<(string, float, float)> { ("w004", 3.84f, .1f) }, why), Is.False, "the old pop");
            why.Clear();
            Assert.That(WeaponVerdict.HandBack(new List<(string, float, float)> { ("w004", .2f, .1f), ("w066", .1f, 0) }, why), Is.True);
            Assert.That(WeaponVerdict.HandBack(new List<(string, float, float)>(), why), Is.True);
            // the switch: one per weapon that lay in the hand; -1 fails by name
            Assert.That(WeaponVerdict.Switch(new List<(string, float)> { ("w004", 0), ("w066", -1) }, why), Is.False);
            Assert.That(why.ToString(), Does.Contain("w066 not measured"));
            why.Clear();
            // lying: a held weapon without a figure fails; one hidden at the fall (waiting) is the game's and passes
            Assert.That(WeaponVerdict.Lying(new List<(string, float, float, bool)> { ("w004", -1, .08f, false) }, why), Is.False);
            why.Clear();
            Assert.That(WeaponVerdict.Lying(new List<(string, float, float, bool)> { ("w066", -1, -1, true) }, why), Is.True, "hidden at the fall, left to the game");
            Assert.That(WeaponVerdict.Lying(new List<(string, float, float, bool)> { ("w004", 0, .08f, false), ("w066", -1, -1, true) }, why), Is.True);
        }

        [Test]
        public void AClearedWeaponHoldsNothingOfItsLastFall()
        {
            var w = new RagdollWeapon { Slot = 3, Bone = 7, Element = 50, Parent = 0, Model = "w004", Pending = true, Laid = true, Switching = true,
                TipKnown = true, GameGripKnown = true, TipFromGame = .2f, SwitchMove = .1f, FromHand = .1f, HoldUntilShown = true, Following = true };
            w.Over.KeepShown = true;
            w.Clear();
            Assert.That((w.Slot, w.Bone, w.Element, w.Parent, w.Model), Is.EqualTo((-1, -1, -1, -1, "")));
            Assert.That(w.Pending || w.Laid || w.Switching || w.TipKnown || w.GameGripKnown || w.HoldUntilShown || w.Following, Is.False);
            Assert.That(w.HandedBack, Is.False);
            Assert.That((w.TipFromGame, w.SwitchMove, w.FromHand), Is.EqualTo((-1f, -1f, -1f)));
            Assert.That(w.TipPart == null && w.Reference == null);
        }

        // ---- the way back ---------------------------------------------------------------------------------------------

        [TestCase(0f)]
        [TestCase(40f)]
        [TestCase(400f)]
        public void TheHandBackArrivesAtTheGamesPoseWithinItsBudget(float distance)
        {
            var way = RagdollReturn.Over(distance);
            Assert.That(way.Total, Is.LessThanOrEqualTo(RagdollReturn.RiseTime + RagdollReturn.LongestRun + 1e-4f), "the budget");
            Assert.That(way.Done(way.Total - .01f), Is.False);
            Assert.That(way.Done(way.Total), Is.True);
            float end = way.Total;
            Assert.That(way.LimpWeight(end), Is.EqualTo(0).Within(1e-5f), "none of the lying pose left");
            Assert.That(way.RunWeight(end), Is.EqualTo(0).Within(1e-5f), "none of the run left");
            Assert.That(way.Offset(end), Is.EqualTo(0).Within(1e-5f), "at the game's place");
            // smooth into the end: the last frame at 60 fps is already nearly there
            float frame = 1f / 60;
            Assert.That(way.Offset(end - frame), Is.LessThan(.02f));
            Assert.That(way.RunWeight(end - frame), Is.LessThan(.05f));
            // hurried (the game needs the fighter as it gets up), every weight still changes continuously from frame to frame
            // (a quick blend over several frames, never a cut), across the hurry itself too, and arrives at the game's
            var hurried = RagdollReturn.Over(distance);
            float at = RagdollReturn.RiseTime * .8f, last = at + RagdollReturn.HurryTime;
            float run = hurried.RunWeight(at - frame), offset = hurried.Offset(at - frame), limp = hurried.LimpWeight(at - frame);
            hurried.Hurry(at);
            for (float t = at; t < last + frame; t += frame)
            {
                Assert.That(Mathf.Abs(hurried.RunWeight(t) - run), Is.LessThan(.4f), $"the run's weight at {t:F3}");
                Assert.That(Mathf.Abs(hurried.Offset(t) - offset), Is.LessThan(.4f), $"the place at {t:F3}");
                Assert.That(Mathf.Abs(hurried.LimpWeight(t) - limp), Is.LessThan(.4f), $"the lying pose at {t:F3}");
                run = hurried.RunWeight(t); offset = hurried.Offset(t); limp = hurried.LimpWeight(t);
            }
            Assert.That(hurried.Done(last + 1e-4f), Is.True);
            Assert.That(hurried.RunWeight(last), Is.EqualTo(0).Within(1e-5f));
            Assert.That(hurried.Offset(last), Is.EqualTo(0).Within(1e-5f));
            // and from where it lay at the start
            Assert.That(way.LimpWeight(0), Is.EqualTo(1).Within(1e-5f));
            Assert.That(way.Offset(0), Is.EqualTo(1).Within(1e-5f));
        }

        [Test]
        public void WhenTheGameNeedsTheFighterTheRestTakesAtMostTheHurryTime()
        {
            var way = RagdollReturn.Over(300);
            float needed = .3f;
            way.Hurry(needed);
            Assert.That(way.Done(needed + RagdollReturn.HurryTime + 1e-4f), Is.True);
            Assert.That(way.Done(needed), Is.False);
            // never backwards: where it was when needed is where the hurry starts
            var plain = RagdollReturn.Over(300);
            Assert.That(way.Planned(needed), Is.EqualTo(plain.Planned(needed)).Within(1e-5f));
            // a second call changes nothing
            way.Hurry(needed + .1f);
            Assert.That(way.Done(needed + RagdollReturn.HurryTime + 1e-4f), Is.True);
        }

        // ---- the game is never changed --------------------------------------------------------------------------------

        /// <summary>Every method and field the compiled code of <paramref name="types"/> uses (calls, field reads and writes, delegates).</summary>
        private static List<MemberInfo> Uses(IEnumerable<Type> types)
        {
            var codes = new Dictionary<short, OpCode>();
            foreach (var f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
                if (f.GetValue(null) is OpCode op) codes[op.Value] = op;
            var used = new List<MemberInfo>();
            const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
            foreach (var type in types)
                foreach (var method in type.GetMethods(all).Cast<MethodBase>().Concat(type.GetConstructors(all)))
                {
                    var il = method.GetMethodBody()?.GetILAsByteArray();
                    if (il == null) continue;
                    for (int i = 0; i < il.Length;)
                    {
                        short value = il[i] == 0xfe ? (short)(0xfe00 | il[i + 1]) : il[i];
                        i += il[i] == 0xfe ? 2 : 1;
                        var op = codes[value];
                        int token = op.OperandType is OperandType.InlineMethod or OperandType.InlineField or OperandType.InlineTok ? BitConverter.ToInt32(il, i) : 0;
                        if (op.OperandType == OperandType.InlineMethod) used.Add(method.Module.ResolveMethod(token, type.IsGenericType ? type.GetGenericArguments() : null, null)!);
                        else if (op.OperandType == OperandType.InlineField) used.Add(method.Module.ResolveField(token)!);
                        i += op.OperandType switch
                        {
                            OperandType.InlineNone => 0,
                            OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
                            OperandType.InlineVar => 2,
                            OperandType.InlineI8 or OperandType.InlineR => 8,
                            OperandType.InlineSwitch => 4 + 4 * BitConverter.ToInt32(il, i),
                            _ => 4,
                        };
                    }
                }
            return used;
        }

        private static IEnumerable<Type> RagdollTypes() =>
            typeof(RagdollDirector).Assembly.GetTypes().Where(t => t.Namespace == typeof(RagdollDirector).Namespace);

        [Test]
        public void TheRagdollsOnlyReadTheGame()
        {
            var types = RagdollTypes().ToList();
            Assert.That(types, Does.Contain(typeof(RagdollDirector)));
            var used = Uses(types);
            // the scan sees what the code does: the physics it steps, the snapshot and the battle view it reads
            Assert.That(used.Any(m => m.DeclaringType == typeof(Physics) && m.Name == nameof(Physics.Simulate)), "the scan finds Physics.Simulate");
            Assert.That(used.Any(m => m.DeclaringType == typeof(StateView3D) && m.Name == nameof(StateView3D.SetOverride)), "the scan finds the drawing seam");
            var forbidden = new List<string>();
            foreach (var m in used)
            {
                var t = m.DeclaringType;
                if (t == null) continue;
                // the native game (writes, input, pause, step, speed, requests) and the host's input, pause and capture
                bool native = t.Namespace == "FFXU.Interop";
                bool host = t == typeof(GameHost) && m.Name is not ("get_Instance" or "get_View" or "get_Game" or "get_Started");
                bool input = t == typeof(GameInput);
                bool settings = t == typeof(UserSettings) && m.Name is "Save" or "set_Speed";
                if (native || host || input || settings) forbidden.Add($"{t.FullName}.{m.Name}");
            }
            Assert.That(forbidden, Is.Empty, "the ragdolls reach the game");
        }

        [Test]
        public void TheScanCatchesAWrite()
        {
            // the check above would see a call into the native game
            var used = Uses(new[] { typeof(Writer) });
            Assert.That(used.Any(m => m.DeclaringType?.Namespace == "FFXU.Interop"), Is.True);
        }

        private static class Writer
        {
            public static void Pause(Interop.FfxGame game) => game.SetPaused(true);
        }

        // ---- the setting ----------------------------------------------------------------------------------------------

        [TestCase("off", false)]
        [TestCase("on", true)]
        [TestCase(null, true)]
        public void TheCommandLineSetsRagdolls(string? value, bool expected)
        {
            var settings = new UserSettings { Ragdolls = true };
            var run = settings.WithOverrides(name => name == "ragdolls" ? value! : null!, _ => false);
            Assert.That(run.Ragdolls, Is.EqualTo(expected));
        }

        // ---- the run cycle ----------------------------------------------------------------------------------------------

        [Test]
        public void ARunCycleIsTakenFromUpdatesInARowAndPlayedLooped()
        {
            var model = new RagdollModel("test", null, new Matrix4x4[2]);
            var p = new Vector3[2]; var r = new Quaternion[2];
            r[0] = r[1] = Quaternion.identity;
            // one update every 1/30 s of game time: the row's x is its update
            void Take(uint from, uint to) { for (uint u = from; u < to; u++) { p[0] = new Vector3(u, 0, 0); model.Record(u, u / 30.0, 60, p, r); } }
            Take(100, 104);
            Assert.That(model.HasRun, Is.False, "four updates are no run");
            Take(200, 212);
            Assert.That(model.HasRun, Is.True);
            Assert.That(model.RunFrames, Is.EqualTo(12), "a gap started a new run");
            Take(300, 320);
            Assert.That(model.RunFrames, Is.EqualTo(12), "a run kept is not replaced");
            Assert.That(model.RunLength, Is.EqualTo(12 / 30f).Within(1e-4f), "twelve rows of 1/30 s");
            var outP = new Vector3[2]; var outR = new Quaternion[2];
            model.Run(1.5f / 30, outP, outR);
            Assert.That(outP[0].x, Is.EqualTo(201.5f).Within(1e-3f));
            model.Run(model.RunLength + 1.5f / 30, outP, outR);
            Assert.That(outP[0].x, Is.EqualTo(201.5f).Within(1e-3f), "looped");
            var full = new RagdollModel("long", null, new Matrix4x4[2]);
            for (uint u = 0; u < 100; u++) full.Record(u, u / 30.0, 60, p, r);
            Assert.That(full.RunFrames, Is.EqualTo(RagdollModel.RunCapacity), "a long run keeps its first updates");
        }

        [Test]
        public void ARunCycleKeepsTheGamesTimeWhateverTheUpdateRate()
        {
            // the same run (x = 100 units a second of game time) seen at 30 updates a second and at 10 (three ticks each)
            var p = new Vector3[1]; var r = new[] { Quaternion.identity };
            var fast = new RagdollModel("fast", null, new Matrix4x4[1]);
            var slow = new RagdollModel("slow", null, new Matrix4x4[1]);
            for (uint u = 0; u < 30; u++) { p[0] = new Vector3(100 * u / 30f, 0, 0); fast.Record(100 + u, 50 + u / 30.0, 60, p, r); }
            for (uint u = 0; u < 10; u++) { p[0] = new Vector3(100 * u / 10f, 0, 0); slow.Record(100 + u, 50 + u / 10.0, 60, p, r); }
            Assert.That(slow.HasRun, Is.True);
            var a = new Vector3[1]; var b = new Vector3[1]; var q = new Quaternion[1];
            foreach (float t in new[] { .05f, .2f, .45f, .7f })
            {
                fast.Run(t, a, q); slow.Run(t, b, q);
                Assert.That(b[0].x, Is.EqualTo(a[0].x).Within(1e-2f), $"at {t} s of game time");
            }
            // a clock that stood still (a paused update) adds no row
            var paused = new RagdollModel("paused", null, new Matrix4x4[1]);
            for (uint u = 0; u < 12; u++) paused.Record(100 + u, u < 6 ? u / 30.0 : 5 / 30.0, 60, p, r);
            Assert.That(paused.RunFrames, Is.EqualTo(6));
        }

        // ---- battle floor placement and visible ground sampling (lane B192) ------------------------------------------

        [Test]
        public void FloorBoxCentersOnDistantBattleArenaAndCatchesARig()
        {
            // Exact kino02 (Sinspawn Gui) arena coordinates: Z = 3177..3248, well outside the old [-2000, +2000] origin box.
            var party = new List<Vector3>
            {
                new Vector3(399.9f, 300.49f, 3247.5f),
                new Vector3(427.1f, 300.49f, 3246.6f),
                new Vector3(448.7f, 300.49f, 3235.5f),
            };
            var fighters = new List<Vector3>(party) { new Vector3(400.0f, 300.49f, 3100.0f) };
            var layout = RagdollFloor.ComputeArena(party, fighters, party[1]);
            var box = RagdollFloor.FloorBoxPose(layout.Centre, layout.PartyFloorY, layout.Radius);

            Assert.That(box.Position.x, Is.EqualTo(layout.Centre.x).Within(1e-3f), "floor box centered on arena X");
            Assert.That(box.Position.z, Is.EqualTo(layout.Centre.z).Within(1e-3f), "floor box centered on arena Z");
            Assert.That(box.Position.y, Is.EqualTo(300.49f).Within(1e-3f));
            Assert.That(Mathf.Abs(party[1].z - box.Position.z), Is.LessThan(box.Size.z * 0.25f), "party well inside floor box");

            // Drop a real RagdollRig at kino02's coordinates and verify it comes to rest on the floor without sinking.
            using var scene = new Scene();
            var k = Humanoid();
            var plan = RagdollPlan.Build(k.Parents.ToArray(), k.Bind, k.Skin, 18f);
            var floorGo = new GameObject("kino02 floor"); scene.Owned.Add(floorGo);
            floorGo.transform.position = box.Position;
            var col = floorGo.AddComponent<BoxCollider>();
            col.size = box.Size; col.center = box.Center;

            var holder = new GameObject("kino02 fighter"); scene.Owned.Add(holder);
            holder.transform.position = party[1];
            holder.transform.rotation = Quaternion.Euler(0, 15, 8);
            var bones = Bones(k, holder.transform, scene);
            foreach (var arm in bones.Where(b => b.name == "arm")) arm.localRotation = Quaternion.Euler(0, 0, arm.localPosition.x < 0 ? 80 : -80);
            var rig = new RagdollRig(plan, bones, holder.transform, false, 70);
            var before = new Vector3[plan.Bodies.Length]; var turn = new Quaternion[plan.Bodies.Length];
            rig.Sample(before, turn);
            rig.Pose(before, turn, 1f / 30, 50);
            Physics.SyncTransforms();
            for (int step = 0; step < 60 * 4; step++)
            {
                Physics.Simulate(RagdollClock.Step);
                if (step % 2 == 1) rig.Stepped();
            }
            Assert.That(rig.Lowest() - layout.PartyFloorY, Is.InRange(-1.5f, 1.5f), "resting on the distant kino02 floor");
            Assert.That(rig.Hips(1).y - layout.PartyFloorY, Is.InRange(0.2f, 6f), "hips down on the floor, not sunk");
            rig.Destroy();
        }

        [Test]
        public void ArenaFloorUsesLowestGroundedPartyFootNotAverage()
        {
            // Jumping ally mid-attack must not raise the floor above grounded party members.
            var jumpingParty = new List<Vector3>
            {
                new Vector3(0f, 0f, 0f),
                new Vector3(20f, 16f, 0f),
                new Vector3(-20f, 0f, 0f),
            };
            var jumpLayout = RagdollFloor.ComputeArena(jumpingParty, jumpingParty, jumpingParty[0]);
            Assert.That(jumpLayout.PartyFloorY, Is.EqualTo(0f).Within(1e-3f));

            // Underwater battle with staggered party elevations (stbv00_12: 37, 43, 70): floor must stay at lowest
            // member (37), never at average (50) which would put the lower fighter 13 units inside the floor box.
            var underwaterParty = new List<Vector3>
            {
                new Vector3(369f, 70f, -260f),
                new Vector3(338f, 37f, -328f),
                new Vector3(379f, 43f, -234f),
            };
            var uwLayout = RagdollFloor.ComputeArena(underwaterParty, underwaterParty, underwaterParty[0]);
            Assert.That(uwLayout.PartyFloorY, Is.EqualTo(37f).Within(1e-3f));

            // Fallen fighter itself mid-jump (16) while grounded allies stand at 0: floor stays at 0.
            var fallenJumper = new List<Vector3>
            {
                new Vector3(0f, 16f, 0f),
                new Vector3(20f, 0f, 0f),
                new Vector3(-20f, 0f, 0f),
            };
            var fallenJumpLayout = RagdollFloor.ComputeArena(fallenJumper, fallenJumper, fallenJumper[0]);
            Assert.That(fallenJumpLayout.PartyFloorY, Is.EqualTo(0f).Within(1e-3f));

            // Off-screen outlier > 40 units below fallen fighter is ignored.
            var outlierParty = new List<Vector3>
            {
                new Vector3(0f, 50f, 0f),
                new Vector3(20f, -10000f, 0f),
            };
            var outlierLayout = RagdollFloor.ComputeArena(outlierParty, outlierParty, outlierParty[0]);
            Assert.That(outlierLayout.PartyFloorY, Is.EqualTo(50f).Within(1e-3f));
        }

        [Test]
        public void VisibleFloorSamplingSnapsFlatGroundBuildsRaisedStepsAndSkipsUnderwaterAndRoofs()
        {
            using var scene = new Scene();
            var ownedAssets = new List<UnityEngine.Object>();
            var verts = new List<Vector3>();
            var tris = new List<int>();
            try
            {
            ClassicLibrary.Part MakeQuad(
                string name, float cx, float cz, float y, float halfSize, int renderQueue,
                bool flipDown = false, int dobjKind = 0, string? shaderName = null,
                bool alphaTest = false, float? zWrite = null, float? dstBlend = null,
                Vector3? localScale = null)
            {
                var go = new GameObject(name); scene.Owned.Add(go);
                if (localScale.HasValue) go.transform.localScale = localScale.Value;
                var mf = go.AddComponent<MeshFilter>();
                var mr = go.AddComponent<MeshRenderer>();
                var shader = (shaderName != null ? Shader.Find(shaderName) : null)
                    ?? Shader.Find("FFXU/Classic/Map")
                    ?? Shader.Find("Hidden/InternalErrorShader")
                    ?? Shader.Find("Sprites/Default");
                var mat = new Material(shader) { name = name, renderQueue = renderQueue };
                if (alphaTest) mat.EnableKeyword("FFX_ALPHA_TEST");
                if (zWrite.HasValue && mat.HasProperty("_ZWrite")) mat.SetFloat("_ZWrite", zWrite.Value);
                if (dstBlend.HasValue && mat.HasProperty("_DstBlend")) mat.SetFloat("_DstBlend", dstBlend.Value);
                ownedAssets.Add(mat);
                mr.sharedMaterial = mat;
                var mesh = new Mesh();
                ownedAssets.Add(mesh);
                float sx = localScale.HasValue ? localScale.Value.x : 1f;
                float sy = localScale.HasValue ? localScale.Value.y : 1f;
                float sz = localScale.HasValue ? localScale.Value.z : 1f;
                mesh.SetVertices(new[]
                {
                    new Vector3((cx - halfSize) / sx, y / sy, (cz - halfSize) / sz),
                    new Vector3((cx - halfSize) / sx, y / sy, (cz + halfSize) / sz),
                    new Vector3((cx + halfSize) / sx, y / sy, (cz + halfSize) / sz),
                    new Vector3((cx + halfSize) / sx, y / sy, (cz - halfSize) / sz),
                });
                // Left-handed Unity CW = upward normal (+Y)
                mesh.SetTriangles(flipDown ? new[] { 0, 2, 1, 0, 3, 2 } : new[] { 0, 1, 2, 0, 2, 3 }, 0);
                mesh.RecalculateBounds();
                mf.sharedMesh = mesh;
                var meta = dobjKind != 0 ? RagdollFloor.MakeTestMeshExtras(dobjKind) : default;
                return new ClassicLibrary.Part(mr, mesh, meta, 0, 0);
            }

            // 1. Flat raised ground slightly above party feet (kino03: party 300.0, visible mesh 300.48),
            // rejecting FFXU renderQueue=2000 sky (DobjKind=1), alpha-test foliage, no-ZWrite decals, blended and water.
            var party = new List<Vector3> { new Vector3(190f, 300.0f, 3150f), new Vector3(225f, 300.0f, 3140f) };
            var flatParts = new List<ClassicLibrary.Part>
            {
                MakeQuad("ridge", 200f, 3145f, 300.48f, 100f, 2000),
                MakeQuad("sky-shell", 200f, 3145f, 301.0f, 100f, 2000, dobjKind: 1),
                MakeQuad("foliage-card", 200f, 3145f, 301.1f, 100f, 2000, alphaTest: true),
                MakeQuad("no-zwrite-decal", 200f, 3145f, 301.2f, 100f, 2000, zWrite: 0f),
                MakeQuad("blended-overlay", 200f, 3145f, 301.3f, 100f, 2000, dstBlend: 1f),
                MakeQuad("water-surface", 200f, 3145f, 301.4f, 100f, 2000, shaderName: "FFXU/Classic/Water"),
                MakeQuad("roof-above-party", 200f, 3145f, 306.0f, 100f, 2000),
                MakeQuad("transparent-layer", 200f, 3145f, 301.2f, 100f, 3000),
            };
            var flatSample = RagdollFloor.SampleVisibleFloor(flatParts, party, new Vector3(207f, 300f, 3145f), 80f, 300.0f, verts, tris);
            Assert.That(flatSample.HasGround, Is.True);
            Assert.That(flatSample.PartyGroundY, Is.EqualTo(300.48f).Within(1e-2f), "snapped to solid opaque ground only");
            Assert.That(flatSample.Uneven, Is.False, "flat ridge needs no extra MeshCollider");
            Assert.That(tris.Count, Is.EqualTo(0));

            // 2. Stepped/raised deck next to party (slik02: deck 50.0, bow stairs 55.0): builds raised local mesh.
            var deckParty = new List<Vector3> { new Vector3(0f, 50.0f, 120f) };
            var steppedParts = new List<ClassicLibrary.Part>
            {
                MakeQuad("main-deck", 0f, 120f, 50.0f, 40f, 2000),
                MakeQuad("bow-stairs", 0f, 175f, 55.0f, 15f, 2000),
                MakeQuad("underside-ceiling", 0f, 175f, 56.0f, 15f, 2000, flipDown: true),
            };
            var stepSample = RagdollFloor.SampleVisibleFloor(steppedParts, deckParty, new Vector3(0f, 50f, 120f), 80f, 50.0f, verts, tris);
            Assert.That(stepSample.HasGround, Is.True);
            Assert.That(stepSample.Uneven, Is.True, "raised deck step detected");
            Assert.That(stepSample.PartyGroundY, Is.EqualTo(50.0f).Within(1e-2f));
            Assert.That(stepSample.MaxGroundY, Is.EqualTo(55.0f).Within(1e-2f));
            Assert.That(stepSample.TriangleCount, Is.EqualTo(2), "keeps only the 2 raised upward-facing stair triangles");
            Assert.That(verts.Count, Is.EqualTo(tris.Count), "no unreferenced dead vertices");

            // 3. Stepped party formation: member A at 50, member B on raised platform at 54; B's floor must NOT be
            // discarded as overhead, and mild slope [100.0, 101.2] picks minimum (100.0) so A is never embedded.
            var steppedParty = new List<Vector3> { new Vector3(0f, 50.0f, 0f), new Vector3(30f, 54.0f, 0f) };
            var steppedFloorParts = new List<ClassicLibrary.Part>
            {
                MakeQuad("lower-step", 0f, 0f, 50.0f, 10f, 2000),
                MakeQuad("upper-step", 30f, 0f, 54.0f, 10f, 2000),
            };
            var steppedPartySample = RagdollFloor.SampleVisibleFloor(steppedFloorParts, steppedParty, new Vector3(15f, 50f, 0f), 80f, 50.0f, verts, tris);
            Assert.That(steppedPartySample.HasGround, Is.True);
            Assert.That(steppedPartySample.PartyGroundY, Is.EqualTo(50.0f).Within(1e-2f));
            Assert.That(steppedPartySample.Uneven, Is.True, "upper step under member B is preserved as raised terrain");
            Assert.That(steppedPartySample.TriangleCount, Is.EqualTo(2));

            var slopeParty = new List<Vector3> { new Vector3(0f, 100.0f, 0f), new Vector3(30f, 101.2f, 0f) };
            var slopeParts = new List<ClassicLibrary.Part>
            {
                MakeQuad("slope-low", 0f, 0f, 100.0f, 10f, 2000),
                MakeQuad("slope-high", 30f, 0f, 101.2f, 10f, 2000),
            };
            var slopeSample = RagdollFloor.SampleVisibleFloor(slopeParts, slopeParty, new Vector3(15f, 100f, 0f), 80f, 100.0f, verts, tris);
            Assert.That(slopeSample.HasGround, Is.True);
            Assert.That(slopeSample.PartyGroundY, Is.EqualTo(100.0f).Within(1e-2f), "takes minimum across grounded feet");

            // 4. Dense flat mesh (> MaxLocalTriangles) preceding raised steps must NOT crowd out raised steps.
            var denseGo = new GameObject("dense-flat"); scene.Owned.Add(denseGo);
            var denseMf = denseGo.AddComponent<MeshFilter>();
            var denseMr = denseGo.AddComponent<MeshRenderer>();
            var denseShader = Shader.Find("FFXU/Classic/Map") ?? Shader.Find("Hidden/InternalErrorShader") ?? Shader.Find("Sprites/Default");
            var denseMat = new Material(denseShader) { name = "dense-flat", renderQueue = 2000 };
            ownedAssets.Add(denseMat);
            denseMr.sharedMaterial = denseMat;
            var denseMesh = new Mesh();
            ownedAssets.Add(denseMesh);
            const int grid = 36; // 36*36*2 = 2592 flat triangles (> 2048 cap)
            var dVerts = new Vector3[(grid + 1) * (grid + 1)];
            var dTris = new int[grid * grid * 6];
            for (int gz = 0; gz <= grid; gz++)
                for (int gx = 0; gx <= grid; gx++)
                    dVerts[gz * (grid + 1) + gx] = new Vector3((gx - grid * 0.5f) * 2f, 0f, (gz - grid * 0.5f) * 2f);
            int ti = 0;
            for (int gz = 0; gz < grid; gz++)
                for (int gx = 0; gx < grid; gx++)
                {
                    int v0 = gz * (grid + 1) + gx;
                    dTris[ti++] = v0; dTris[ti++] = v0 + grid + 1; dTris[ti++] = v0 + grid + 2;
                    dTris[ti++] = v0; dTris[ti++] = v0 + grid + 2; dTris[ti++] = v0 + 1;
                }
            denseMesh.SetVertices(dVerts);
            denseMesh.SetTriangles(dTris, 0);
            denseMesh.RecalculateBounds();
            denseMf.sharedMesh = denseMesh;
            var denseParts = new List<ClassicLibrary.Part>
            {
                new ClassicLibrary.Part(denseMr, denseMesh, default, 0, 0),
                MakeQuad("raised-step-after-dense", 0f, 30f, 5.0f, 8f, 2000),
            };
            var denseSample = RagdollFloor.SampleVisibleFloor(denseParts, new List<Vector3> { Vector3.zero }, Vector3.zero, 80f, 0f, verts, tris);
            Assert.That(denseSample.HasGround, Is.True);
            Assert.That(denseSample.Uneven, Is.True, "raised step kept despite >2048 flat triangles ahead of it");
            Assert.That(denseSample.TriangleCount, Is.EqualTo(2));
            Assert.That(verts.Count, Is.EqualTo(6), "no dead vertices from flat mesh");

            // 5. Negative-scale mirrored map part produces upward MeshCollider triangles that catch Raycast and a Rig.
            var mirrorParts = new List<ClassicLibrary.Part>
            {
                MakeQuad("mirror-base", 0f, 0f, 10.0f, 30f, 2000, flipDown: true, localScale: new Vector3(-1f, 1f, 1f)),
                MakeQuad("mirror-step", 0f, 30f, 15.0f, 20f, 2000, flipDown: true, localScale: new Vector3(-1f, 1f, 1f)),
            };
            var mirrorSample = RagdollFloor.SampleVisibleFloor(mirrorParts, new List<Vector3> { new Vector3(0f, 10f, 0f) }, new Vector3(0f, 10f, 15f), 80f, 10f, verts, tris);
            Assert.That(mirrorSample.HasGround && mirrorSample.Uneven && mirrorSample.TriangleCount == 2, Is.True);
            var colGo = new GameObject("mirror-col"); scene.Owned.Add(colGo);
            var colMesh = new Mesh(); ownedAssets.Add(colMesh);
            colMesh.SetVertices(verts);
            colMesh.SetTriangles(tris, 0, true);
            var mc = colGo.AddComponent<MeshCollider>();
            mc.sharedMesh = colMesh;
            Physics.SyncTransforms();
            Assert.That(mc.Raycast(new Ray(new Vector3(0f, 20f, 30f), Vector3.down), out var hit, 15f), Is.True, "downward ray hits mirrored step");
            Assert.That(hit.point.y, Is.EqualTo(15f).Within(1e-2f));

            // 6. Underwater swimmers high above seabed (lchb08: party 510, pool floor 500): HasGround false, stays at 510.
            var swimParty = new List<Vector3> { new Vector3(-20f, 510.0f, 0f) };
            var poolParts = new List<ClassicLibrary.Part> { MakeQuad("pool-bottom", 0f, 0f, 500.0f, 80f, 2000) };
            var swimSample = RagdollFloor.SampleVisibleFloor(poolParts, swimParty, new Vector3(-20f, 510f, 0f), 80f, 510.0f, verts, tris);
            Assert.That(swimSample.HasGround, Is.False);
            Assert.That(swimSample.PartyGroundY, Is.EqualTo(510.0f).Within(1e-2f));
            }
            finally
            {
                foreach (var obj in ownedAssets) if (obj != null) UnityEngine.Object.DestroyImmediate(obj);
            }
        }

        [Test]
        public void RescueLiftClearsBothHipsAndLowestCapsuleAboveFloor()
        {
            // Upright buried body: hips at 296 (4 below floor 300), feet at 292 (8 below floor 300), size 18.
            float lift = RagdollFloor.RescueLift(floorY: 300f, hipsY: 296f, lowestY: 292f, rigSize: 18f);
            Assert.That(292f + lift, Is.GreaterThanOrEqualTo(300.5f - 1e-4f), "lowest capsule lifted clear of floor");
            Assert.That(296f + lift, Is.GreaterThanOrEqualTo(300f + 0.15f * 18f - 1e-4f), "hips above floor");
            // Already well above floor: clamped to 0 (never negative).
            Assert.That(RagdollFloor.RescueLift(floorY: 300f, hipsY: 310f, lowestY: 305f, rigSize: 18f), Is.EqualTo(0f));
        }

        // ---- lane B278: nothing PhysX can't take reaches it ----------------------------------------------------------

        /// <summary>A humanoid rig on its own bones (the bones then set by <paramref name="pose"/>), kinematic until posed.</summary>
        private static (RagdollRig Rig, List<Transform> Bones, RagdollPlan Plan) GuardRig(Scene scene, bool pusher, Action<List<Transform>>? pose = null,
            Action<RagdollPlan>? plan = null)
        {
            var k = Humanoid();
            var p = RagdollPlan.Build(k.Parents.ToArray(), k.Bind, k.Skin, 18f);
            plan?.Invoke(p);
            var holder = new GameObject("holder"); scene.Owned.Add(holder);
            var bones = Bones(k, holder.transform, scene);
            pose?.Invoke(bones);
            return (new RagdollRig(p, bones, holder.transform, pusher, 70), bones, p);
        }

        private static void AllFinite(RagdollRig rig, string what)
        {
            for (int b = 0; b < rig.Parts.Length; b++)
            {
                var body = rig.Parts[b].Body;
                Assert.That(RagdollGuard.Place(body.position), $"{what}: body {b} at {body.position}");
                Assert.That(RagdollGuard.Turn(body.rotation), $"{what}: body {b} turned {body.rotation}");
            }
        }

        private static void Fall(RagdollRig rig)
        {
            var before = new Vector3[rig.Parts.Length]; var turn = new Quaternion[rig.Parts.Length];
            rig.Sample(before, turn);
            rig.Pose(before, turn, 1f / 30, 50);
            Physics.SyncTransforms();
        }

        [Test]
        public void TheGuardTakesOnlyPlacesTurnsSpeedsAndCapsulesPhysXCanTake()
        {
            Assert.That(RagdollGuard.Place(new Vector3(10, 0, -40)));
            Assert.That(RagdollGuard.Place(new Vector3(float.NaN, 0, 0)), Is.False, "NaN");
            Assert.That(RagdollGuard.Place(new Vector3(0, float.PositiveInfinity, 0)), Is.False, "infinite");
            Assert.That(RagdollGuard.Place(new Vector3(0, 0, 1e9f)), Is.False, "huge");
            Assert.That(RagdollGuard.Turn(Quaternion.identity));
            Assert.That(RagdollGuard.Turn(new Quaternion(0, 0, 0, 0)), Is.False, "a zero quaternion");
            Assert.That(RagdollGuard.Turn(new Quaternion(float.NaN, 0, 0, 1)), Is.False, "a NaN quaternion");
            Assert.That(RagdollGuard.Speed(new Vector3(0, 5e5f, 0), RagdollGuard.MostSpeed), Is.False, "too fast");
            Assert.That(RagdollGuard.SafeSpeed(new Vector3(float.NaN, 0, 0), RagdollGuard.MostSpeed), Is.EqualTo(Vector3.zero));
            Assert.That(RagdollGuard.Capsule(1, 4), Is.Null);
            Assert.That(RagdollGuard.Capsule(0, 4), Is.Not.Null, "no size");
            Assert.That(RagdollGuard.Capsule(float.NaN, 4), Is.Not.Null, "NaN radius");
            Assert.That(RagdollGuard.Capsule(1, 1e7f), Is.Not.Null, "huge");
        }

        [Test]
        public void ARigPosedAtNaNIsRefusedAndNoBodyReachesPhysX()
        {
            using var scene = new Scene();
            // a body fitted to a skin that read NaN (an unreadable or collapsed mesh): the fall would hand PhysX a NaN body
            var (rig, _, _) = GuardRig(scene, false, plan: p => p.Bodies[3].Centre = new Vector3(float.NaN, 0, 0));
            Assert.That(rig.Broken, Is.Not.Null, "a NaN pose breaks the rig");
            Fall(rig);
            AllFinite(rig, "NaN pose");
            Assert.That(rig.Parts.All(p => p.Body.isKinematic && !p.Body.detectCollisions), "no body of a broken rig takes part in a step");
            Physics.Simulate(RagdollClock.Step);
            rig.Destroy();
        }

        /// <summary>
        /// Lane B482 review: an outfit swap collapses the bone of a part the game hides (FFX-2/HD Rikku's forearm under her
        /// claw, <c>HiddenScale</c>), so the ragdoll made at her KO must not size that body from the collapsed scale: it
        /// was a capsule of no size, the guard refused the whole rig and she never fell. A collapsed bone's body keeps the
        /// size it has at the rig's own scale, and the rig is made.
        /// </summary>
        [Test]
        public void ARigWithACollapsedHiddenPartStillFalls()
        {
            using var scene = new Scene();
            var k = Humanoid();
            var plan = RagdollPlan.Build(k.Parents.ToArray(), k.Bind, k.Skin, 18f);
            var holder = new GameObject("holder"); scene.Owned.Add(holder);
            var bones = Bones(k, holder.transform, scene);
            var whole = new RagdollRig(plan, bones, holder.transform, false, 70);
            Assert.That(whole.Broken, Is.Null);
            // the right forearm (side +1): every body fitted to it or a bone below it shrinks with it
            int fore = bones.FindLastIndex(b => b.name == "forearm");
            bool Under(int bone) { for (int i = bone; i >= 0; i = k.Parents[i]) if (i == fore) return true; return false; }
            var hit = new List<int>();
            for (int b = 0; b < plan.Bodies.Length; b++) if (Under(plan.Bodies[b].Fit)) hit.Add(b);
            Assert.That(hit, Is.Not.Empty, "a body is fitted at or below the forearm: "
                + string.Join(", ", plan.Bodies.Select(x => k.Names[x.Lead] + "/" + k.Names[x.Fit])));
            var wholeRadius = hit.Select(b => whole.Parts[b].Capsule.radius).ToArray();
            var wholeReach = hit.Select(b => (whole.Parts[b].At.position - bones[plan.Bodies[b].Fit].position).magnitude).ToArray();
            whole.Destroy();
            // the swap collapses the forearm (and so its hand and fingers) as StateView3D.CollapseHiddenParts does
            bones[fore].localScale = Vector3.one * StateView3D.BoneDriver.HiddenScale;
            var rig = new RagdollRig(plan, bones, holder.transform, false, 70);
            Assert.That(rig.Broken, Is.Null, "a collapsed hidden part does not refuse the ragdoll");
            for (int i = 0; i < hit.Count; i++)
            {
                Assert.That(rig.Parts[hit[i]].Capsule.radius, Is.EqualTo(wholeRadius[i]).Within(1e-3f), "the collapsed part keeps its body's size");
                float reach = (rig.Parts[hit[i]].At.position - bones[plan.Bodies[hit[i]].Fit].position).magnitude;
                Assert.That(reach, Is.EqualTo(wholeReach[i]).Within(1e-3f), "and its centre as far from its bone");
            }
            Assert.That(rig.Parts.All(p => p.Capsule.radius >= RagdollGuard.LeastRadius));
            rig.Destroy();
        }

        [Test]
        public void ARigWithACapsuleOfNoSizeIsRefused()
        {
            using var scene = new Scene();
            var (rig, _, plan) = GuardRig(scene, false, plan: p => p.Bodies[2].Radius = 0);
            Assert.That(rig.Broken, Does.Contain("no size"), "a zero-size capsule breaks the rig");
            Assert.That(rig.Parts.All(p => p.Capsule.radius >= RagdollGuard.LeastRadius), "no capsule of no size is made");
            rig.Destroy();
        }

        [Test]
        public void ARigAtAHugePlaceIsRefused()
        {
            using var scene = new Scene();
            // a body fitted out of all reason (1e9 from its bone): it would land far outside PhysX's bounds
            var (rig, _, _) = GuardRig(scene, false, plan: p => p.Bodies[1].Centre = new Vector3(1e9f, 0, 0));
            Assert.That(rig.Broken, Is.Not.Null);
            AllFinite(rig, "huge place");
            rig.Destroy();
        }

        [Test]
        public void APusherFollowingAPoseItCannotTakeStopsBeforeMovingAnyBody()
        {
            using var scene = new Scene();
            var (rig, bones, _) = GuardRig(scene, true);
            rig.Reach(true);
            Assert.That(rig.Broken, Is.Null, "a sound pusher comes into reach");
            rig.Follow(true, 1);
            Physics.Simulate(RagdollClock.Step);
            // the pose it follows turns to NaN (a body fitted to a bad skin): the next follow moves nothing
            rig.Parts[2].Centre = new Vector3(float.NaN, 0, 0);
            // the transforms: a broken rig leaves the physics scene (B278 review), and an inactive body reads no place
            var placed = rig.Parts.Select(p => p.At.position).ToArray();
            rig.Follow(true, 1);
            Assert.That(rig.Broken, Is.Not.Null, "a pose it can't take breaks the pusher");
            Physics.Simulate(RagdollClock.Step);
            AllFinite(rig, "pusher after a bad pose");
            for (int b = 0; b < placed.Length; b++) Assert.That(rig.Parts[b].At.position, Is.EqualTo(placed[b]), $"body {b} not moved");
            rig.Destroy();
        }

        [Test]
        public void AStepThatLeavesABodyOutOfReasonBreaksTheRigBeforeTheNext()
        {
            using var scene = new Scene();
            var (rig, _, _) = GuardRig(scene, false);
            Fall(rig);
            Assert.That(rig.Validate(), "a sound rig after its fall");
            rig.Parts[3].Body.position = new Vector3(0, 5e6f, 0);
            Assert.That(rig.Validate(), Is.False, "a body thrown out of reach");
            Assert.That(rig.Broken, Is.Not.Null);
            rig.Destroy();
        }

        [Test]
        public void ARigBrokenBetweenStepsLeavesThePhysicsSceneAtOnce()
        {
            // B278 review: at ×4 one frame runs up to eight steps and the director drops a broken rig only after them; a
            // rig Validate breaks after the first must take no part in the rest
            using var scene = new Scene();
            var (rig, bones, _) = GuardRig(scene, false);
            Fall(rig);
            Assert.That(InScene(rig, bones[0].position), "a falling rig is in the scene");
            rig.Parts[3].Body.position = new Vector3(0, 5e6f, 0);
            Assert.That(rig.Validate(), Is.False);
            Physics.SyncTransforms();
            Assert.That(rig.Parts.All(p => !p.Body.gameObject.activeInHierarchy), "a broken rig's bodies leave the physics scene");
            Assert.That(InScene(rig, bones[0].position), Is.False, "the next step of the same frame never meets it");
            Physics.Simulate(RagdollClock.Step);
            rig.Destroy();
        }

        [Test]
        public void TheVerifyScanNamesAJointToADestroyedBodyAndABadCapsule()
        {
            using var scene = new Scene();
            var (rig, _, _) = GuardRig(scene, false);
            Assert.That(RagdollGuard.Scan(rig, "c003#4"), Is.Null, "a sound rig");
            int child = Array.FindIndex(rig.Parts, p => p.Joint != null);
            var parent = rig.Parts[child].Joint!.connectedBody;
            UnityEngine.Object.DestroyImmediate(parent);
            var why = RagdollGuard.Scan(rig, "c003#4");
            Assert.That(why, Does.Contain("c003#4"), "it names the owner");
            Assert.That(why, Does.Contain("destroyed"), "a joint linked to a destroyed body (or the destroyed body)");
            rig.Destroy();

            var (other, _, _) = GuardRig(scene, false);
            other.Parts[1].Capsule.radius = 0;
            Assert.That(RagdollGuard.Scan(other, "m125#9"), Does.Contain("no size"));
            Assert.That(RagdollGuard.Scan(other, "m125", 9, "pusher"), Does.StartWith("m125#9 (pusher) body 1").And.Contain("no size"));
            other.Destroy();
        }

        [Test]
        public void TheVerifyScanOfASoundRigAllocatesNothing()
        {
            // lane B278: --ragdoll-verify scans every rig before each step; names are made only for a bad value
            using var scene = new Scene();
            var (rig, _, _) = GuardRig(scene, false);
            string? found = null;
            Allocations.None("a sound rig's scan", () => found = RagdollGuard.Scan(rig, "c003", 4, "KO'd"));
            Assert.That(found, Is.Null);
            rig.Destroy();
        }

        /// <summary>Whether a sphere at <paramref name="at"/> meets any of the rig's capsules in the physics scene now.</summary>
        private static bool InScene(RagdollRig rig, Vector3 at)
        {
            foreach (var c in Physics.OverlapSphere(at, 50f, ~0, QueryTriggerInteraction.Collide))
                foreach (var p in rig.Parts) if (c == p.Capsule) return true;
            return false;
        }

        [Test]
        public void ADestroyedRigLeavesThePhysicsSceneBeforeTheNextStep()
        {
            using var scene = new Scene();
            var pending = new List<GameObject>();
            // play mode: Object.Destroy leaves the rig until the frame's end; the director steps PhysX before that
            RagdollRig.DeferredDestroyForTests = pending.Add;
            try
            {
                var (pusher, bones, _) = GuardRig(scene, true);
                pusher.Reach(true);
                Physics.SyncTransforms();
                Assert.That(InScene(pusher, bones[0].position), "a pusher in reach is in the scene");
                // the fighter falls: its pusher goes and its limp rig is made on the same bones, in the same frame
                pusher.Destroy();
                var limp = new RagdollRig(pusher.Plan, bones, bones[0].parent, false, 70);
                Fall(limp);
                Assert.That(InScene(pusher, bones[0].position), Is.False, "the step after a drop never meets the dropped rig");
                Assert.That(InScene(limp, bones[0].position), "the limp rig is in the scene");
                Assert.That(pusher.Awake, Is.False);
                for (int k = 0; k < 4; k++) Physics.Simulate(RagdollClock.Step);
                Assert.That(limp.Validate(), "the limp rig falls soundly alone");
                limp.Destroy();
            }
            finally
            {
                RagdollRig.DeferredDestroyForTests = null;
                foreach (var go in pending) if (go != null) UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void AParkedPusherIsOutOfTheSceneUntilItComesBackIntoReach()
        {
            using var scene = new Scene();
            var (pusher, bones, _) = GuardRig(scene, true);
            pusher.Reach(true);
            Physics.SyncTransforms();
            Assert.That(InScene(pusher, bones[0].position), "a pusher in reach is in the scene");
            // its fighter falls: the pusher is parked before the limp rig is made on the same bones
            pusher.Park();
            var limp = new RagdollRig(pusher.Plan, bones, bones[0].parent, false, 70);
            Fall(limp);
            Assert.That(pusher.Awake, Is.False);
            // not only out of collisions (detectCollisions off leaves its kinematic actors in the scene): out of PhysX
            Assert.That(pusher.Parts.All(p => !p.Body.gameObject.activeInHierarchy), "a parked pusher's bodies leave the physics scene");
            Assert.That(InScene(pusher, bones[0].position), Is.False, "a parked pusher shares no step with the limp rig");
            for (int k = 0; k < 4; k++) Physics.Simulate(RagdollClock.Step);
            Assert.That(limp.Validate(), "the limp rig falls soundly alone");
            // it stands again: the limp rig goes and the same pusher comes back where the bones are (nothing made anew)
            limp.Destroy();
            pusher.Reach(true);
            Physics.SyncTransforms();
            Assert.That(pusher.Awake);
            Assert.That(InScene(pusher, bones[0].position), "the parked pusher is back in the scene");
            pusher.Follow(true, 1);
            Physics.Simulate(RagdollClock.Step);
            AllFinite(pusher, "pusher back from parking");
            pusher.Destroy();
        }

        [Test]
        public void ManyFallsAndRefusalsInARowNeverHandPhysXABadBody()
        {
            using var scene = new Scene();
            var floor = new GameObject("floor"); scene.Owned.Add(floor);
            var box = floor.AddComponent<BoxCollider>(); box.size = new Vector3(400, 10, 400); box.center = new Vector3(0, -5, 0);
            var rng = new System.Random(278);
            var rigs = new List<RagdollRig>();
            for (int fall = 0; fall < 24; fall++)
            {
                int kind = fall % 4;
                var (rig, _, _) = GuardRig(scene, fall % 5 == 4,
                    bones => bones[0].position = new Vector3((float)rng.NextDouble() * 60 - 30, 4, (float)rng.NextDouble() * 60 - 30),
                    p =>
                    {
                        if (kind == 1) p.Bodies[2].Axis = new Vector3(float.NaN, 0, 0);
                        if (kind == 2) p.Bodies[4].Centre = new Vector3(0, float.PositiveInfinity, 0);
                        if (kind == 3) p.Bodies[5].Radius = 0;
                    });
                // a pusher that turns bad mid-battle
                if (rig.Pusher && fall % 2 == 0) rig.Parts[1].Centre = new Vector3(0, 1e9f, 0);
                if (rig.Pusher) rig.Reach(true); else Fall(rig);
                rigs.Add(rig);
                // at x4: four steps an update, the pushers following each
                for (int k = 1; k <= 4; k++)
                {
                    foreach (var r in rigs) if (r.Pusher && r.Awake) r.Follow(k == 1, k / 4f);
                    Physics.Simulate(RagdollClock.Step);
                    foreach (var r in rigs) r.Validate();
                }
                foreach (var r in rigs) AllFinite(r, $"fall {fall}");
                // the oldest goes (a revive or a third fall's teardown), as the director does mid-battle
                if (rigs.Count > 4) { rigs[0].Destroy(); rigs.RemoveAt(0); }
            }
            foreach (var r in rigs) r.Destroy();
        }

        // ---- lane B334: physical KO hit force & direction -----------------------------------------------------------

        [Test]
        public void PhysicalDirectHitGetsStrongerPushThanMagicAndScalesWithHitSize()
        {
            // Yuna (3475 MaxHP) hit by Spectral Keeper's physical attack (1415 dmg) vs magic vs heavy blow (2757 dmg)
            float phys1415 = RagdollDirector.HitPushSpeed(1415, 3475, physical: true, directHit: true);
            float magic1415 = RagdollDirector.HitPushSpeed(1415, 3475, physical: false, directHit: true);
            float splash1415 = RagdollDirector.HitPushSpeed(1415, 3475, physical: true, directHit: false);
            Assert.That(phys1415, Is.GreaterThan(magic1415 * 1.3f), "physical direct hit packs more kinetic energy than magic");
            Assert.That(phys1415, Is.GreaterThan(24f), "1415 physical KO push is noticeably stronger than the old ~14 u/s");
            Assert.That(splash1415, Is.EqualTo(Mathf.Log10(1415) * 0.45f * RagdollDirector.UnitsPerMetre).Within(1e-3f), "nearby splash keeps original curve");

            // Scales monotonically with damage and share of MaxHP, and stays safely bounded below MostSpeed
            float phys300 = RagdollDirector.HitPushSpeed(300, 600, physical: true, directHit: true);
            float phys2757 = RagdollDirector.HitPushSpeed(2757, 3475, physical: true, directHit: true);
            float phys9999 = RagdollDirector.HitPushSpeed(9999, 3475, physical: true, directHit: true);
            float phys99999 = RagdollDirector.HitPushSpeed(99999, 9999, physical: true, directHit: true);
            Assert.That(phys300, Is.GreaterThan(18f), "sub-1000 direct lethal physical hit still gets a real push");
            Assert.That(phys2757, Is.GreaterThan(phys1415));
            Assert.That(phys9999, Is.GreaterThan(phys2757));
            Assert.That(phys99999, Is.LessThanOrEqualTo(44f), "clamped within arena-safe speed");
            Assert.That(RagdollDirector.HitPushSpeed(0, 3475, physical: true, directHit: true), Is.EqualTo(0f));

            // Relative MaxHP share: same damage hits a fragile target harder than a high-HP tank
            float fragile = RagdollDirector.HitPushSpeed(1500, 1500, physical: true, directHit: true);
            float tank = RagdollDirector.HitPushSpeed(1500, 9999, physical: true, directHit: true);
            Assert.That(fragile, Is.GreaterThan(tank), "a full-HP lethal blow transfers more knockback than a small chip");
        }

        [Test]
        public void DirectHitPushesAwayFromAttackerWhileSplashPushesOutwardFromImpact()
        {
            var keeper = new Vector3(0f, 0f, 0f);
            var yuna = new Vector3(64f, 0f, 36f);
            var yunaHips = new Vector3(64f, 9f, 36f); // directly above her feet (targetPos)
            var expectedAway = new Vector3(64f, 0f, 36f).normalized;

            // Direct hit: pushes cleanly away from Spectral Keeper instead of degenerate (hips - feet) -> Vector3.forward
            var directDir = RagdollDirector.HitPushDirection(yunaHips, yuna, keeper, directHit: true);
            Assert.That(Vector3.Dot(directDir, expectedAway), Is.GreaterThan(0.999f), "direct hit pushes away from attacker");

            // Splash on a different nearby body: pushes radially outward from the impact point
            var tidusHips = new Vector3(64f, 9f, -36f);
            var splashDir = RagdollDirector.HitPushDirection(tidusHips, yuna, keeper, directHit: false);
            Assert.That(Vector3.Dot(splashDir, Vector3.back), Is.GreaterThan(0.999f), "splash pushes outward from impact");
        }

        [Test]
        public void HitPushSpeedAndDirectionHandleEdgeCasesWithoutNaNOrAllocation()
        {
            // Zero and negative damage (including misses/int.MinValue) never push
            foreach (int d in new[] { 0, -1, int.MinValue })
            {
                Assert.That(RagdollDirector.HitPushSpeed(d, 0, true, true), Is.EqualTo(0f));
                Assert.That(RagdollDirector.HitPushSpeed(d, 1, false, true), Is.EqualTo(0f));
                Assert.That(RagdollDirector.HitPushSpeed(d, 9999, true, false), Is.EqualTo(0f));
            }

            // Tiny damage (1) and huge damage (int.MaxValue) with maxHp = 0, 1, negative, normal: finite and bounded
            foreach (int dmg in new[] { 1, 9, 10, 500, 9999, 99999, int.MaxValue })
            foreach (int maxHp in new[] { -10, 0, 1, 500, 9999, int.MaxValue })
            foreach (bool phys in new[] { true, false })
            {
                float direct = RagdollDirector.HitPushSpeed(dmg, maxHp, phys, directHit: true);
                float splash = RagdollDirector.HitPushSpeed(dmg, maxHp, phys, directHit: false);
                Assert.That(RagdollGuard.Finite(direct) && direct >= 8f && direct <= 44f, Is.True,
                    $"direct speed out of range for dmg={dmg} maxHp={maxHp} phys={phys}: {direct}");
                Assert.That(RagdollGuard.Finite(splash) && splash >= 6f && splash <= 22f, Is.True,
                    $"splash speed out of range for dmg={dmg} maxHp={maxHp} phys={phys}: {splash}");
            }

            // Attacker at victim's exact spot (zero horizontal vector) and null attacker fall back to a finite unit vector
            var spot = new Vector3(64f, 0f, 36f);
            var hips = new Vector3(64f, 9f, 36f);
            var zeroVecDir = RagdollDirector.HitPushDirection(hips, spot, spot, directHit: true);
            Assert.That(zeroVecDir, Is.EqualTo(Vector3.forward));
            var nullAttackerDir = RagdollDirector.HitPushDirection(hips, spot, null, directHit: true);
            Assert.That(nullAttackerDir, Is.EqualTo(Vector3.forward));

            // Non-finite (NaN, Infinity) and huge (overflowing sqrMagnitude) coordinates never produce NaN or zero vector
            var badInputs = new[]
            {
                new Vector3(float.NaN, 0f, 0f),
                new Vector3(float.PositiveInfinity, 0f, 0f),
                new Vector3(float.NegativeInfinity, 0f, 10f),
                new Vector3(1e20f, 0f, 1e20f),
            };
            foreach (var bad in badInputs)
            {
                var d1 = RagdollDirector.HitPushDirection(bad, spot, Vector3.zero, directHit: true);
                var d2 = RagdollDirector.HitPushDirection(hips, spot, bad, directHit: true);
                var d3 = RagdollDirector.HitPushDirection(hips, bad, Vector3.zero, directHit: false);
                foreach (var dir in new[] { d1, d2, d3 })
                {
                    Assert.That(RagdollGuard.Finite(dir), Is.True, $"non-finite direction {dir} for input {bad}");
                    Assert.That(dir.magnitude, Is.EqualTo(1f).Within(1e-3f), $"non-unit direction {dir} for input {bad}");
                    Assert.That(dir.y, Is.EqualTo(0f), "push direction is horizontal");
                }
            }

            // Zero allocations per call
            if (AllocCounter.Available)
            {
                // Warm up JIT
                float acc = RagdollDirector.HitPushSpeed(1415, 3475, true, true);
                Vector3 v = RagdollDirector.HitPushDirection(hips, spot, Vector3.zero, true);
                long used = Allocations.LeastBytes(() =>
                {
                    long b0 = AllocCounter.TotalBytes();
                    for (int i = 0; i < 1000; i++)
                    {
                        acc += RagdollDirector.HitPushSpeed(1415 + i, 3475, (i & 1) == 0, (i & 2) == 0);
                        v += RagdollDirector.HitPushDirection(hips, spot, Vector3.zero, (i & 1) == 0);
                    }
                    return AllocCounter.Since(b0);
                });
                Assert.That(used, Is.EqualTo(0), $"HitPushSpeed/HitPushDirection must allocate 0 B (got {used} B, {acc}, {v})");
            }
        }

        [Test]
        public void HitNumberClassificationHandlesMultiHitMissesMpAndCatchup()
        {
            static BattleNumber Num(byte battler, int value, byte digits, byte colour, byte word, byte age, byte life = 30) =>
                new BattleNumber { Battler = battler, Value = value, Digits = digits, Colour = colour, Word = word, Age = age, Life = life };

            var empty = new List<BattleNumber>();

            // Miss, Immune, Overkill text, MP loss, Heal, 0-damage, and expired numbers never push
            var ignored = new List<BattleNumber>
            {
                Num(1, -1, 0, 0, 0x3b, 0),   // Miss
                Num(1, -1, 0, 0, 0x3c, 0),   // Immune
                Num(1, -1, 0, 2, 0x3d, 0),   // Overkill word
                Num(1, 120, 3, 0, 0x3a, 0),  // MP drain (value > 0, colour 0, word 0x3a)
                Num(1, 1500, 4, 1, 0, 0),    // Heal (colour 1)
                Num(1, 0, 1, 0, 0, 0),       // 0 damage
                Num(1, 999, 3, 0, 0, 30, 30), // Expired (Age >= Life)
            };
            foreach (var n in ignored)
                Assert.That(RagdollDirector.ClassifyHitNumber(n, ignored, empty, true, 0, 100, 100).Push, Is.False,
                    $"non-HP-damage number (val={n.Value} col={n.Colour} word=0x{n.Word:x} age={n.Age}) must not push");

            // Multi-hit with repeated identical damage values (e.g. 9999 then 9999): second hit (Age=0) is not shadowed by first (Age=3 -> 4)
            var prevMulti = new List<BattleNumber> { Num(1, 9999, 4, 0, 0, 3) };
            var curMulti = new List<BattleNumber> { Num(1, 9999, 4, 0, 0, 4), Num(1, 9999, 4, 0, 0, 0) };
            Assert.That(RagdollDirector.ClassifyHitNumber(curMulti[0], curMulti, prevMulti, true, 1, 105, 100).Push, Is.False, "aged first hit stays seen");
            var secondHit = RagdollDirector.ClassifyHitNumber(curMulti[1], curMulti, prevMulti, true, 1, 105, 100);
            Assert.That(secondHit.Push, Is.True, "second identical multi-hit (Age=0) must push");
            Assert.That(secondHit.CatchupLethal, Is.False);

            // Multi-hit lethal catch-up: earlier non-lethal hit (Age=4) must yield to the younger lethal hit (Age=1)
            var prevCatchup = new List<BattleNumber> { Num(1, 100, 3, 0, 0, 3), Num(1, 2500, 4, 0, 0, 0) };
            var curCatchup = new List<BattleNumber> { Num(1, 100, 3, 0, 0, 4), Num(1, 2500, 4, 0, 0, 1) };
            Assert.That(RagdollDirector.ClassifyHitNumber(curCatchup[0], curCatchup, prevCatchup, true, 0, 110, 110).Push, Is.False,
                "older non-lethal hit must not steal catch-up push");
            var lethalCatchup = RagdollDirector.ClassifyHitNumber(curCatchup[1], curCatchup, prevCatchup, true, 0, 110, 110);
            Assert.That(lethalCatchup.Push, Is.True, "youngest lethal hit delivers catch-up push");
            Assert.That(lethalCatchup.CatchupLethal, Is.True);

            // Zero allocations per call
            if (AllocCounter.Available)
            {
                var r = RagdollDirector.ClassifyHitNumber(curMulti[1], curMulti, prevMulti, true, 1, 105, 100);
                long used = Allocations.LeastBytes(() =>
                {
                    long b0 = AllocCounter.TotalBytes();
                    for (int i = 0; i < 1000; i++)
                        r = RagdollDirector.ClassifyHitNumber(curCatchup[i & 1], curCatchup, prevCatchup, true, 0, 110, 110);
                    return AllocCounter.Since(b0);
                });
                Assert.That(used, Is.EqualTo(0), $"ClassifyHitNumber must allocate 0 B (got {used} B, {r})");
            }
        }
    }
}
