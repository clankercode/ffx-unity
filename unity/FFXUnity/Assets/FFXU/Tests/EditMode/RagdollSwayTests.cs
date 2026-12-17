// FFXU (lane B488, the underwater ragdolls' cost): a settled body sleeps where it floats, drawn swaying in the current, and
// wakes for whatever reaches it; a pusher's following keeps its rules.
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using FFXU.Runtime;
using FFXU.Runtime.Battle.Ragdolls;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests
{
    public sealed partial class RagdollTests
    {
        // ---- lane B488: asleep where it floats, swaying in the current ---------------------------------------------------

        /// <summary>
        /// A body let go at a height through water, stepped the way the director steps it: <see cref="RagdollDirector.Water"/>,
        /// then PhysX only while something is awake, with the pushers in reach. <paramref name="swaying"/> false: always
        /// simulated, as before B488 (<c>--ragdoll-sway=sim</c>). A floor at 0.
        /// </summary>
        private sealed class Afloat : IDisposable
        {
            public readonly Scene Scene = new();
            public readonly RagdollRig Rig;
            public readonly RagdollBody Body;
            public readonly RagdollWaves Waves = new();
            public readonly List<RagdollRig> Pushers = new();
            public double Time;
            /// <summary>The physics steps taken.</summary>
            public int Steps;
            private readonly bool _swaying;

            public Afloat(float height, bool swaying = true, int seed = 0)
            {
                _swaying = swaying;
                var k = Humanoid();
                var plan = RagdollPlan.Build(k.Parents.ToArray(), k.Bind, k.Skin, 18f);
                var holder = new GameObject("holder"); Scene.Owned.Add(holder);
                holder.transform.position = new Vector3(0, height, 0);
                holder.transform.rotation = Quaternion.Euler(0, 30, 80);
                var floor = new GameObject("floor"); Scene.Owned.Add(floor);
                var box = floor.AddComponent<BoxCollider>(); box.size = new Vector3(400, 10, 400); box.center = new Vector3(0, -5, 0);
                var bones = Bones(k, holder.transform, Scene);
                var rest = new List<Matrix4x4>();
                foreach (var t in bones) rest.Add(Matrix4x4.TRS(t.localPosition, t.localRotation, t.localScale));
                Rig = new RagdollRig(plan, bones, holder.transform, false, 70, null, rest);
                Rig.SetMedium(RagdollMedium.Under);
                var before = new Vector3[plan.Bodies.Length]; var turn = new Quaternion[plan.Bodies.Length];
                Rig.Sample(before, turn);
                Rig.Pose(before, turn, 1f / 30, 50);
                Physics.SyncTransforms();
                Body = new RagdollBody { Battler = seed, Rig = Rig, Seed = seed };
            }

            /// <summary>One step of game time, as the director's loop gives it (an update of one step).</summary>
            public void Step()
            {
                Time += RagdollClock.Step;
                Body.Age += RagdollClock.Step;
                Rig.Ease(RagdollClock.Step);
                bool was = Rig.Asleep;
                Rig.Begin();
                bool simulate;
                if (_swaying) simulate = RagdollDirector.Water(Body, Rig, Rig.Medium, Rig.Parts[0].Body.position, 0, Time, Waves, Time, Pushers);
                else { RagdollDirector.Float(Body, Rig, Rig.Medium, Rig.Parts[0].Body.position.y, Time, Waves, Time); simulate = true; }
                // lane B488: the step it woke in, and where its hips were put before the step moved them
                Woke = was && !Rig.Asleep;
                WokeAt = Woke ? Rig.Parts[0].Body.position : Vector3.zero;
                if (simulate)
                {
                    Physics.Simulate(RagdollClock.Step);
                    RagdollDirector.SteppedBody(Body);
                    Steps++;
                }
                Rig.Stepped();
                Rig.Write(1);
            }

            /// <summary>Steps until the body is asleep (true) or <paramref name="seconds"/> pass (false).</summary>
            public bool Sleeps(float seconds = 10)
            {
                for (int i = 0; i < seconds * 60 && !Rig.Asleep; i++) Step();
                return Rig.Asleep;
            }

            /// <summary>The drawn hips.</summary>
            public Vector3 Hips => Rig.Hips(1);
            /// <summary>Lane B488: whether the last step woke the body, and where its hips were put then.</summary>
            public bool Woke;
            public Vector3 WokeAt;

            /// <summary>Whether every body of the rig sleeps in PhysX.</summary>
            public bool Sleeping
            {
                get { foreach (var part in Rig.Parts) if (!part.Body.IsSleeping()) return false; return true; }
            }

            public void Dispose()
            {
                Rig.Destroy();
                foreach (var p in Pushers) p.Destroy();
                Scene.Dispose();
            }
        }

        private static float Flat(Vector3 v) { v.y = 0; return v.magnitude; }

        /// <summary>The rms way of <paramref name="hips"/> about their mean, level: the size of a sway.</summary>
        private static float SwayOf(IReadOnlyList<Vector3> hips)
        {
            var mean = Vector3.zero;
            foreach (var p in hips) mean += p;
            mean /= hips.Count;
            float way = 0;
            foreach (var p in hips) way += (p.x - mean.x) * (p.x - mean.x) + (p.z - mean.z) * (p.z - mean.z);
            return Mathf.Sqrt(way / hips.Count);
        }

        [Test]
        public void ASettledBodySleepsWhereItFloatsAndIsDrawnSwayingInTheCurrent()
        {
            // B488: a body that has floated calmly about its rest height for a second (long before the 9 s its own drift takes
            // to fade) is put to sleep: nothing is simulated for it and its bodies stay where they are, while the drawn body
            // goes on swaying and turning in the current
            using var a = new Afloat(6);
            int step = 0;
            while (!a.Rig.Asleep && step < 60 * 10) { a.Step(); step++; }
            Assert.That(a.Rig.Asleep, Is.True, "it falls asleep once it floats calmly");
            Assert.That(step, Is.GreaterThanOrEqualTo(60), "not while it is still falling");
            Assert.That(step, Is.LessThan(60 * 8), "within a few seconds of the fall");
            Assert.That(a.Sleeping, Is.True, "every body of it sleeps");
            int steps = a.Steps;
            var still = a.Rig.Parts[0].Body.position;
            var drawn = new Vector3[81];
            var turned = new float[81];
            for (int i = 0; i < 80 * 20; i++)
            {
                a.Step();
                if (i % 20 == 0) { drawn[i / 20] = a.Hips; turned[i / 20] = Quaternion.Angle(Quaternion.identity, a.Rig.Sway.Turn); }
            }
            Assert.That(a.Steps, Is.EqualTo(steps), "nothing is stepped for it: PhysX has nothing to do for a body asleep");
            Assert.That(a.Sleeping, Is.True, "and nothing wakes it");
            Assert.That((a.Rig.Parts[0].Body.position - still).magnitude, Is.LessThan(1e-4f), "its bodies stay where they slept");
            float sway = SwayOf(drawn);
            float away = drawn.Max(p => Flat(p - still));
            Debug.Log($"B488 asleep {step / 60f:F2} s after its fall; over the 26 s after: the drawn hips sway {sway:F2} units rms about their mean "
                + $"({sway / 18f * 100:F1}% of the body), at most {away:F2} from where they sleep, turned from the start up to {turned.Max():F1}°");
            Assert.That(sway, Is.GreaterThan(.03f * 18), "the drawn body sways in the current");
            Assert.That(sway, Is.LessThan(.35f * 18), "about a fifth of a body each way, as the simulated body's");
            Assert.That(away, Is.LessThan(.75f * 18), "a sway, not a journey");
            Assert.That(turned.Max(), Is.GreaterThan(3f), "and it turns");
        }

        [Test]
        public void TheDrawnSwayKeepsTheSimulatedBodysSwayAndTurn()
        {
            // B488, "the look must not change": the same body twice from the same fall, once asleep and swaying and once
            // simulated as before; over the 20 s from its 20th the size of its sway (the hips' way about their mean, level)
            // and its turn (the hips' mean turn rate) are the simulated body's, within 20%
            (float Sway, float Turn, bool Asleep) Run(bool swaying)
            {
                using var a = new Afloat(6, swaying);
                double turn = 0;
                var hips = new List<Vector3>();
                for (int i = 0; i < 60 * 40; i++)
                {
                    a.Step();
                    if (i < 60 * 20 || i % 6 != 0) continue;
                    hips.Add(a.Hips);
                    turn += swaying ? a.Rig.Sway.Spin.magnitude : a.Rig.Parts[0].Body.angularVelocity.magnitude;
                }
                return (SwayOf(hips), (float)(turn / hips.Count) * Mathf.Rad2Deg, a.Rig.Asleep);
            }
            var sim = Run(false);
            var sway = Run(true);
            Assert.That(sway.Asleep, Is.True, "the one that can sleep does");
            Assert.That(sim.Asleep, Is.False);
            Debug.Log($"B488 the drawn sway against the simulated body, 20 s each: the hips' sway {sway.Sway:F2} against {sim.Sway:F2} units rms "
                + $"({sway.Sway / sim.Sway:P0}), the hips' turn {sway.Turn:F2} against {sim.Turn:F2} deg/s ({sway.Turn / sim.Turn:P0})");
            Assert.That(sim.Sway, Is.GreaterThan(.03f * 18), "the simulated body sways (the reference is worth something)");
            Assert.That(sim.Turn, Is.GreaterThan(1.5f), "and turns");
            Assert.That(sway.Sway, Is.EqualTo(sim.Sway).Within(.2 * sim.Sway), "the drawn sway is the simulated body's size, within 20%");
            Assert.That(sway.Turn, Is.EqualTo(sim.Turn).Within(.2 * sim.Turn), "and its turn is the simulated body's, within 20%");
        }

        [Test]
        public void AWaveWakesASleepingBodyBeforeItArrives()
        {
            using var a = new Afloat(6);
            Assert.That(a.Sleeps(), Is.True, "asleep to begin with");
            // a hit 1.5 s of front away
            var from = a.Hips + Vector3.right * (1.5f * RagdollWaves.FrontSpeed);
            from.y = 0;
            double at = a.Time;
            a.Waves.Add(from, 200f, 30f, a.Time);
            int woke = -1, steps = a.Steps;
            var drawn = Vector3.zero;
            for (int i = 0; i < 180 && woke < 0; i++)
            {
                drawn = a.Hips;
                a.Step();
                if (!a.Rig.Asleep) woke = i;
            }
            Assert.That(woke, Is.GreaterThanOrEqualTo(0), "the front wakes the body");
            float left = 1.5f - (float)(a.Time - at);
            Assert.That(left, Is.InRange(.1f, RagdollWaves.Lead + .05f), $"it wakes within the lead of the front ({left:F2} s before it arrives)");
            Assert.That(a.Sleeping, Is.False, "and is simulated again");
            Assert.That(a.Steps, Is.GreaterThan(steps));
            Assert.That(a.Woke, Is.True, "it woke in a step of its own");
            Assert.That((a.WokeAt - drawn).magnitude, Is.LessThan(1e-3f), "where it was drawn: no jump as it wakes");
            Assert.That(a.Rig.Broken, Is.Null);
            // the front passes and moves it, as it moves a floating body that never slept. A woken body needs a calm
            // second to sleep again, longer than the pulse: it is simulated while the wave passes
            Assert.That(RagdollSway.CalmSeconds, Is.GreaterThan(RagdollWaves.PulseSeconds), "a body woken for a wave outlives the wave's pulse");
            int since = 0;
            for (; since < 60 * RagdollSway.CalmSeconds - 6; since++) a.Step();
            Assert.That(a.Rig.Asleep, Is.False, "awake while the wave passes");
            for (; since < 60 * 4; since++) a.Step();
            Debug.Log($"B488 a wave woke the body {left:F2} s before its front; 4 s on it is {Flat(a.Hips - drawn):F1} from where it was, "
                + $"and it is {(a.Rig.Asleep ? "asleep and swaying again" : "still simulated")}");
            Assert.That(Flat(a.Hips - drawn), Is.GreaterThan(2f), "the wave moved it");
            // left alone, it sleeps again
            Assert.That(a.Sleeps(15), Is.True, "once it has floated calmly again and the wave is gone");
        }

        [Test]
        public void AStandingModelOutOfReachOfItsCapsulesDoesNotKeepABodyAwake()
        {
            // a battle's neighbours: a standing model nearer to a floating body than their two sizes added (as the party
            // stands in its formation, or a fiend a little way off), with none of its capsules near the body's
            using var a = new Afloat(6);
            var (pusher, bones, _) = GuardRig(a.Scene, true);
            pusher.Reach(true);
            Physics.SyncTransforms();
            a.Pushers.Add(pusher);
            float hips = .8f * (pusher.Size + a.Rig.Size);
            bones[0].parent.position = new Vector3(hips, 0, 0);
            pusher.Follow(true, 1);
            Assert.That(a.Sleeps(15), Is.True, $"a body floats calmly and sleeps with a standing model {hips:F0} units off, out of reach of its capsules");
        }

        [Test]
        public void TheWayBetweenTwoRigsIsMeasuredBetweenTheirCapsulesAsTheyStand()
        {
            using var a = new Afloat(6);
            Assert.That(a.Sleeps(), Is.True, "asleep to begin with");
            var (pusher, bones, _) = GuardRig(a.Scene, true);
            pusher.Reach(true);
            Physics.SyncTransforms();
            float reach = RagdollDirector.Reach * pusher.Size;
            // a standing model off toward the floating body's feet: the way between them is what is left of the 40 units
            // between their hips once the feet and the model's legs are taken off, and it grows as the model steps back
            bones[0].parent.position = new Vector3(40f, 0, 0);
            pusher.Follow(true, 1);
            float far = a.Rig.Gap(pusher);
            Assert.That(far, Is.InRange(40f - .6f * a.Rig.Size - .3f * pusher.Size, 40f - .3f * a.Rig.Size - .1f * pusher.Size), "most of the way between their hips");
            Assert.That(a.Rig.Gap(pusher, reach), Is.EqualTo(reach).Within(1e-3f), "asked whether anything is within reach: nothing is");
            Assert.That(RagdollDirector.Reaches(pusher, a.Rig, a.Hips), Is.False, "so the body is not kept awake");
            bones[0].parent.position = new Vector3(24f, 0, 0);
            pusher.Follow(true, 1);
            Assert.That(far - a.Rig.Gap(pusher), Is.EqualTo(16f).Within(.5f), "16 units nearer: 16 units less way between them");
            // stepped nearer until its capsules are half the reach from the body's: the way itself, the same from either side
            float x = 24f;
            while (x > 0 && a.Rig.Gap(pusher) > .5f * reach) { x -= .25f; bones[0].parent.position = new Vector3(x, 0, 0); pusher.Follow(true, 1); }
            float space = a.Rig.Gap(pusher, reach);
            Assert.That(space, Is.GreaterThan(0f).And.LessThanOrEqualTo(.5f * reach), "within reach, touching nothing");
            Assert.That(pusher.Gap(a.Rig, reach), Is.EqualTo(space).Within(1e-3f), "the same from the pusher's side");
            Assert.That(RagdollDirector.Reaches(pusher, a.Rig, a.Hips), Is.True, "so the body would be kept awake");
            // a body asleep and swaying is taken where it is drawn: drawn 2 units toward the pusher, nearer by no more than that
            a.Rig.Sway.Offset = a.Rig.Sway.WasOffset = new Vector3(2f, 0, 0);
            Assert.That(a.Rig.Gap(pusher), Is.GreaterThan(space - reach).And.LessThan(space), "where it is drawn");
        }

        [Test]
        public void APusherThatComesToABodyWakesItBeforeItTouchesIt()
        {
            using var a = new Afloat(6);
            Assert.That(a.Sleeps(), Is.True, "asleep to begin with");
            var (pusher, bones, _) = GuardRig(a.Scene, true);
            pusher.Reach(true);
            Physics.SyncTransforms();
            a.Pushers.Add(pusher);
            var walker = bones[0].parent;
            var hips = a.Hips;
            hips.y = 0;
            walker.position = hips + new Vector3(0, 0, 150);
            pusher.Follow(true, 1);
            int woke = -1;
            float gap = 0;
            // it walks straight at the body, 30 units a second
            void Walk()
            {
                var to = a.Hips - pusher.Parts[0].Target;
                to.y = 0;
                walker.position += to.normalized * (30 * RagdollClock.Step);
                pusher.Follow(true, 1);
            }
            for (int i = 0; i < 60 * 12 && woke < 0; i++)
            {
                Walk();
                a.Step();
                if (!a.Rig.Asleep) { woke = i; gap = Flat(pusher.Parts[0].Target - a.Hips); }
            }
            Assert.That(woke, Is.GreaterThanOrEqualTo(0), "the pusher wakes the body");
            // it wakes with the pusher's capsules within reach of the body's and touching none of them: the step they came within it
            float reach = RagdollDirector.Reach * pusher.Size, space = a.Rig.Gap(pusher);
            Assert.That(space, Is.GreaterThan(0f), "before anything touches it");
            Assert.That(space, Is.LessThanOrEqualTo(reach + .2f), "as soon as the pusher's capsules are within reach");
            Assert.That(space, Is.GreaterThan(reach - 1f), "no later than the step they came within it");
            Assert.That(a.Sleeping, Is.False, "and it is simulated again before anything touches it");
            // it walks on into the body: the body is shoved aside, as a floating body always was
            var before = a.Hips;
            for (int i = 0; i < 60 * 4; i++) { Walk(); a.Step(); }
            Debug.Log($"B488 a pusher woke the body {gap:F1} units from it; walked on: the body {Flat(a.Hips - before):F1} from where it was, "
);
            Assert.That(Flat(a.Hips - before), Is.GreaterThan(2f), "the body is shoved out of the pusher's way");
            Assert.That(a.Rig.Broken, Is.Null);
        }

        [Test]
        public void ABodyDoesNotSleepWhileAPusherIsNearOrAWaveIsComing()
        {
            using var a = new Afloat(6);
            Assert.That(a.Sleeps(), Is.True, "asleep to begin with");
            var (pusher, bones, _) = GuardRig(a.Scene, true);
            pusher.Reach(true);
            Physics.SyncTransforms();
            a.Pushers.Add(pusher);
            // woken by hand, with a pusher standing beside its hips: its capsules within reach of the body's (half the reach
            // between them), touching nothing, keeping its place beside them while the body sways in the current
            a.Rig.Rouse();
            float reach = RagdollDirector.Reach * pusher.Size;
            var hips0 = a.Rig.Parts[0].Body.position;
            float z = 12f;
            bones[0].parent.position = new Vector3(hips0.x, 0, hips0.z + z);
            pusher.Follow(true, 1);
            while (z > 0 && a.Rig.Gap(pusher) > .5f * reach) { z -= .25f; bones[0].parent.position = new Vector3(hips0.x, 0, hips0.z + z); pusher.Follow(true, 1); }
            var beside = bones[0].parent.position;
            void Beside()
            {
                var hips = a.Rig.Parts[0].Body.position;
                bones[0].parent.position = beside + new Vector3(hips.x - hips0.x, 0, hips.z - hips0.z);
                pusher.Follow(true, 1);
            }
            Debug.Log($"B488 a pusher standing beside the body's hips: its capsules {a.Rig.Gap(pusher):F2} units from the body's (the reach {reach:F2})");
            Assert.That(a.Rig.Gap(pusher), Is.GreaterThan(0f).And.LessThanOrEqualTo(.5f * reach), "within reach, touching nothing");
            for (int step = 0; step < 60 * 4 && a.Rig.Sway.Calm < RagdollSway.CalmSeconds; step++) { Beside(); a.Step(); }
            for (int again = 0; again < 30; again++) { Beside(); a.Step(); }
            Assert.That(a.Rig.Sway.Calm, Is.GreaterThanOrEqualTo(RagdollSway.CalmSeconds), "it has floated calmly long enough to sleep");
            Assert.That(a.Rig.Asleep, Is.False, "but it does not while a pusher's capsules are within reach of its");
            // the pusher goes out of reach: it sleeps
            pusher.Reach(false);
            Assert.That(a.Sleeps(4), Is.True, "and does once nothing is near");
            // woken by hand and floating calmly, it does not sleep under a wave that is coming for it
            a.Rig.Rouse();
            var from = a.Hips + Vector3.left * (1.3f * RagdollWaves.FrontSpeed);
            from.y = 0;
            a.Waves.Add(from, 200f, 30f, a.Time);
            for (int i = 0; i < 66; i++) a.Step();
            Assert.That(a.Rig.Asleep, Is.False, "awake with the front 0.2 s out");
            Assert.That(a.Sleeps(15), Is.True, "and asleep again once the wave is past");
        }

        [Test]
        public void ABodyWokenByATouchIsPutWhereItWasDrawn()
        {
            // B488: PhysX wakes a sleeping body when something touches it in a step (a body of another rig falling onto it).
            // What the director does after the step puts it where it was drawn, keeping the step's motion, and gives the
            // sway up
            using var a = new Afloat(6);
            Assert.That(a.Sleeps(), Is.True);
            for (int i = 0; i < 60; i++) a.Step();
            var sway = a.Rig.Sway;
            Assert.That(sway.Offset.magnitude, Is.GreaterThan(.1f), "it has swayed from where it sleeps");
            foreach (var part in a.Rig.Parts) part.Body.WakeUp();
            Physics.Simulate(RagdollClock.Step);
            Assert.That(a.Sleeping, Is.False, "woken");
            var pose = a.Rig.Parts.Select(p => (p.Body.position, p.Body.rotation)).ToArray();
            var speed = a.Rig.Parts.Select(p => p.Body.linearVelocity).ToArray();
            RagdollDirector.SteppedBody(a.Body);
            Assert.That(a.Rig.Asleep, Is.False, "the sway is given up");
            for (int b = 0; b < a.Rig.Parts.Length; b++)
            {
                sway.Place(b == 0, pose[b].Item1, pose[b].Item2, out var at, out var turn);
                Assert.That((a.Rig.Parts[b].Body.position - at).magnitude, Is.LessThan(1e-3f), $"body {b} where it was drawn, after the step's own motion");
                Assert.That(Quaternion.Angle(a.Rig.Parts[b].Body.rotation, turn), Is.LessThan(.01f), $"body {b} turned as it was drawn");
                Assert.That((a.Rig.Parts[b].Body.linearVelocity - speed[b]).magnitude, Is.LessThan(1e-3f), $"body {b} keeps the motion the step gave it");
            }
            Assert.That(a.Rig.Broken, Is.Null);
            // from there it is a floating body again: simulated, and asleep once more when calm
            a.Step();
            Assert.That(a.Sleeping, Is.False, "simulated: a step is taken for it");
            Assert.That(a.Sleeps(15), Is.True);
        }

        [Test]
        public void ALimbWokenAloneWakesTheBodyWhereItIsDrawn()
        {
            // B488: a touch may wake one body of a sleeping rig and not its hips. What the director does after the step
            // goes by any body of the rig being awake, not by the hips alone: else the limb would go on being drawn
            // where it slept while PhysX has it moving
            using var a = new Afloat(6);
            Assert.That(a.Sleeps(), Is.True);
            for (int i = 0; i < 60; i++) a.Step();
            var sway = a.Rig.Sway;
            Assert.That(sway.Offset.magnitude, Is.GreaterThan(.1f), "it has swayed from where it sleeps");
            var drawn = new Vector3[a.Rig.Parts.Length];
            var turned = new Quaternion[a.Rig.Parts.Length];
            for (int b = 0; b < drawn.Length; b++) a.Rig.Drawn(b, out drawn[b], out turned[b]);
            var limb = a.Rig.Parts[a.Rig.Parts.Length - 1].Body;
            limb.WakeUp();
            Assert.That(a.Rig.Parts[0].Body.IsSleeping, Is.True, "the hips still sleep");
            RagdollDirector.SteppedBody(a.Body);
            Assert.That(a.Rig.Asleep, Is.False, "the body wakes with its limb: the sway is given up");
            for (int b = 0; b < drawn.Length; b++)
            {
                Assert.That((a.Rig.Parts[b].Body.position - drawn[b]).magnitude, Is.LessThan(1e-3f), $"body {b} where it was drawn");
                Assert.That(Quaternion.Angle(a.Rig.Parts[b].Body.rotation, turned[b]), Is.LessThan(.01f), $"body {b} turned as it was drawn");
            }
            Assert.That(a.Rig.Broken, Is.Null);
            // from there it is a floating body again: simulated, and asleep once more when calm
            Assert.That(a.Sleeps(15), Is.True);
        }

        [Test]
        public void ABlastsKickAndALoweredFloorWakeABodyWhereItIsDrawn()
        {
            using var a = new Afloat(6);
            Assert.That(a.Sleeps(), Is.True);
            for (int i = 0; i < 60; i++) a.Step();
            var drawn = a.Hips;
            RagdollDirector.LowerFloor(new List<RagdollBody> { a.Body }, -5f);
            Assert.That(a.Rig.Asleep, Is.False, "a floor that drops under it wakes it");
            Assert.That(a.Sleeping, Is.False);
            Assert.That((a.Rig.Parts[0].Body.position - drawn).magnitude, Is.LessThan(1e-3f), "where it was drawn");
            Assert.That(a.Sleeps(15), Is.True, "and it sleeps again once calm");
            for (int i = 0; i < 60; i++) a.Step();
            drawn = a.Hips;
            var sway = a.Rig.Sway;
            var hips = sway.Pivot + sway.Offset;
            var kick = new Vector3(20, 10, 0);
            // what each body is given: the sway's own motion (as Rouse gives it) and the kick's change of speed
            var motion = new Vector3[a.Rig.Parts.Length];
            for (int b = 0; b < motion.Length; b++)
            {
                a.Rig.Drawn(b, out var at, out _);
                motion[b] = b == 0 ? sway.Speed + Vector3.Cross(sway.Spin, at - hips) : sway.Speed;   // lane B488: the root alone spins
            }
            RagdollDirector.Kick(a.Rig, kick, Vector3.up);
            Assert.That(a.Rig.Asleep, Is.False, "a hit's kick wakes it");
            Assert.That(a.Sleeping, Is.False);
            Assert.That((a.Rig.Parts[0].Body.position - drawn).magnitude, Is.LessThan(1e-3f), "where it was drawn");
            for (int b = 0; b < motion.Length; b++)
            {
                Assert.That((a.Rig.Parts[b].Body.linearVelocity - motion[b]).magnitude, Is.LessThan(1e-3f), $"body {b} moves as the sway moved");
                Assert.That((a.Rig.Parts[b].Body.angularVelocity - (b == 0 ? sway.Spin : Vector3.zero)).magnitude, Is.LessThan(1e-3f),
                    $"body {b} spins as it was drawn to: the root alone");
            }
            // the kick is a change of speed the next step gives every body, on top of that motion (less a step's drag) ...
            float spin = SpinAboutUp(a.Rig), hipsInertia = InertiaAboutUp(a.Rig.Parts[0].Body);
            Physics.Simulate(RagdollClock.Step);
            Debug.Log($"B488 a blast's kick on a body asleep and swaying: its bodies moved at {motion[0].magnitude:F2} and spun at {sway.Spin.magnitude:F2} rad/s; "
                + $"a step after the kick the hips move at {a.Rig.Parts[0].Body.linearVelocity.magnitude:F2} (the kick alone {kick.magnitude:F2})");
            for (int b = 0; b < motion.Length; b++)
                Assert.That((a.Rig.Parts[b].Body.linearVelocity - (motion[b] + kick)).magnitude, Is.LessThan(kick.magnitude * .1f), $"body {b} takes the kick");
            // ... and the tumble (1 rad/s of the hips about up here) a change of spin: about that axis the rig's angular
            // momentum grows by what the hips' inertia gives 1 rad/s, less a step's drag (the joints only hand it between
            // the bodies, so the hips' own spin is not the measure of it)
            float turn = SpinAboutUp(a.Rig) - spin;
            Debug.Log($"B488 a blast's tumble on a body asleep and swaying: about up the rig's angular momentum grew by {turn / hipsInertia:F2} of the hips' 1 rad/s");
            Assert.That(Mathf.Abs(turn - hipsInertia), Is.LessThan(.2f * hipsInertia), "the blast's tumble is given to the body");
        }

        /// <summary>Lane B488: a body's inertia about the world's up axis: its tensor, diagonal about its principal axes, turned as the body is.</summary>
        private static float InertiaAboutUp(Rigidbody body)
        {
            var up = Quaternion.Inverse(body.rotation * body.inertiaTensorRotation) * Vector3.up;
            return Vector3.Dot(Vector3.Scale(body.inertiaTensor, up), up);
        }

        /// <summary>
        /// Lane B488: a rig's angular momentum about the world's up axis, about its centre of mass. The joints only hand
        /// momentum between the bodies: what changes it is a torque from outside (a blast's tumble), the drag, the water.
        /// </summary>
        private static float SpinAboutUp(RagdollRig rig)
        {
            var centre = Vector3.zero; var speed = Vector3.zero; float mass = 0;
            foreach (var part in rig.Parts) { centre += part.Body.position * part.Body.mass; speed += part.Body.linearVelocity * part.Body.mass; mass += part.Body.mass; }
            centre /= mass; speed /= mass;
            float spin = 0;
            foreach (var part in rig.Parts)
            {
                var body = part.Body;
                spin += body.mass * Vector3.Cross(body.position - centre, body.linearVelocity - speed).y;
                var toAxes = Quaternion.Inverse(body.rotation * body.inertiaTensorRotation);
                spin += Vector3.Dot(Vector3.Scale(body.inertiaTensor, toAxes * Vector3.up), toAxes * body.angularVelocity);
            }
            return spin;
        }

        [Test]
        public void TheDrawnRootTurnsAloneAndStopsWhereItsJointsHoldIt()
        {
            // B488. In the game's models only the root turns while the body floats (19-29°) and its joints hold it there; the other
            // parts keep their pose (within 2.5°). So a body asleep and drawn swaying turns its root alone, and no further than the
            // joints it has with its children allow. A spin is left in the sway (the water's own turn is left out of it): more than
            // those joints can take, 142° of it. At every quarter second the drawn root is inside those joints; within the first it
            // is held at one of their limits and stays held, it turns by less than half the free spin's way, and once the spin has
            // died down it does not move.
            using var a = new Afloat(6);
            Assert.That(a.Sleeps(), Is.True);
            var rig = a.Rig;
            var medium = rig.Medium;
            var start = rig.Parts[0].NowTurn;
            var root = new float[12];
            var at = new bool[12];
            rig.Sway.Spin = new Vector3(1f, 2.5f, 7.5f);
            for (int i = 0; i <= 165; i++)
            {
                if (i % 15 == 0)
                {
                    rig.Drawn(0, out _, out var turn);
                    root[i / 15] = Quaternion.Angle(start, turn);
                    at[i / 15] = JointsOfTheRootHold(rig, turn, i / 15);
                }
                rig.Swayed(medium, Vector3.zero, Vector3.zero);
            }
            float limbs = 0;
            for (int b = 1; b < rig.Parts.Length; b++)
            {
                rig.Drawn(b, out _, out var turn);
                limbs = Mathf.Max(limbs, Quaternion.Angle(rig.Parts[b].NowTurn, turn));
            }
            string row = string.Join(" ", root.Select(x => x.ToString("F1")));
            string held = string.Join("", at.Select(x => x ? "+" : "-"));
            Debug.Log($"B488 the drawn root with a spin left in it, each quarter second: {row}; held at a limit: {held}; the other parts turn at most {limbs:F2}°");
            Assert.That(root[1], Is.GreaterThan(3f), $"the root turns: {row}");
            Assert.That(limbs, Is.LessThan(.01f), "the rest of the body keeps the pose it sleeps in: the root turns alone");
            Assert.That(at.Skip(1).All(x => x), Is.True, $"held by a joint of the root at its limit from the first quarter second on: {held}");
            Assert.That(root.Max(), Is.LessThan(60f), $"it turns by less than half the free spin's 142°: {row}");
            Assert.That(Mathf.Abs(root[^1] - root[^3]), Is.LessThan(.5f), $"and once the spin has died down it stays: {row}");
        }

        // The drawn root's turn, in each joint the root has with a child of its own, is within that joint's limits; says whether one
        // of them is at its limit.
        private static bool JointsOfTheRootHold(RagdollRig rig, Quaternion drawn, int sample)
        {
            bool atLimit = false;
            for (int c = 1; c < rig.Parts.Length; c++)
            {
                var joint = rig.Parts[c].Joint;
                if (rig.Plan.Bodies[c].Parent != 0 || joint == null) continue;
                var now = Quaternion.Inverse(rig.Parts[c].NowTurn) * drawn * rig.Parts[c].RestTurn;
                RagdollRig.SwingTwist(now, joint.axis, out float swing, out float twist);
                Assert.That(swing, Is.LessThanOrEqualTo(joint.angularYLimit.limit + .5f), $"sample {sample}, part {c}: the drawn root swings {swing:F1}° where its joint allows {joint.angularYLimit.limit:F0}°");
                Assert.That(Mathf.Abs(twist), Is.LessThanOrEqualTo(joint.highAngularXLimit.limit + .5f), $"sample {sample}, part {c}: the drawn root twists {twist:F1}° where its joint allows {joint.highAngularXLimit.limit:F0}°");
                atLimit |= swing >= joint.angularYLimit.limit - 1.5f || Mathf.Abs(twist) >= joint.highAngularXLimit.limit - 1.5f;
            }
            return atLimit;
        }

        [Test]
        public void ASleepingBodiesBonesFollowItsSwayAndItWakesThere()
        {
            using var a = new Afloat(6);
            Assert.That(a.Sleeps(), Is.True);
            var rig = a.Rig;
            var rest = rig.Parts.Select(p => (p.Now, p.NowTurn)).ToArray();
            var pivot = rig.Sway.Pivot;
            var offset = new Vector3(2, 1, -3);
            var turn = Quaternion.Euler(0, 90, 20);
            rig.Sway.Offset = rig.Sway.WasOffset = offset;
            rig.Sway.Turn = rig.Sway.WasTurn = turn;
            rig.Write(1);
            Assert.That((a.Hips - (pivot + offset)).magnitude, Is.LessThan(1e-3f), "the drawn hips are moved by the sway");
            for (int b = 0; b < rig.Parts.Length; b++)
            {
                rig.Drawn(b, out var at, out var rotation);
                // lane B488: the root turns about the pivot; the rest keeps the pose it sleeps in and goes with the hips
                var want = b == 0 ? pivot + offset + turn * (rest[b].Item1 - pivot) : rest[b].Item1 + offset;
                var wantTurn = b == 0 ? turn * rest[b].Item2 : rest[b].Item2;
                Assert.That((at - want).magnitude, Is.LessThan(1e-3f), $"body {b}: moves with the hips");
                Assert.That(Quaternion.Angle(rotation, wantTurn), Is.LessThan(.01f), $"body {b}: turned as the root alone turns");
                var lead = rig.Parts[b].Lead;
                Assert.That((lead.position - (at + rotation * rig.Parts[b].LeadAt)).magnitude, Is.LessThan(1e-3f), $"body {b}'s bone is where it is drawn");
                Assert.That(Quaternion.Angle(lead.rotation, rotation * rig.Parts[b].LeadTurn), Is.LessThan(.01f));
            }
            // between two updates the drawing goes from one sway to the other, as any body's does
            rig.Sway.WasOffset = Vector3.zero;
            rig.Sway.WasTurn = Quaternion.identity;
            Assert.That((rig.Hips(.5f) - (pivot + offset * .5f)).magnitude, Is.LessThan(1e-3f), "half way from where it was drawn to where it is");
            rig.Begin();
            Assert.That((rig.Hips(0) - (pivot + offset)).magnitude, Is.LessThan(1e-3f), "an update that carries steps starts from what was drawn");
            // it wakes there, moving as the sway moves: every body with the sway's speed, the root alone with the sway's spin
            var speed = new Vector3(1, 0, 0);
            var spin = new Vector3(0, .5f, 0);
            rig.Sway.Speed = speed;
            rig.Sway.Spin = spin;
            rig.Rouse();
            Assert.That(rig.Asleep, Is.False, "the sway is given up");
            Assert.That(a.Sleeping, Is.False, "every body wakes");
            for (int b = 0; b < rig.Parts.Length; b++)
            {
                var want = b == 0 ? pivot + offset + turn * (rest[b].Item1 - pivot) : rest[b].Item1 + offset;
                var wantTurn = b == 0 ? turn * rest[b].Item2 : rest[b].Item2;
                var body = rig.Parts[b].Body;
                Assert.That((body.position - want).magnitude, Is.LessThan(1e-3f), $"body {b} wakes where it was drawn");
                Assert.That(Quaternion.Angle(body.rotation, wantTurn), Is.LessThan(.01f), $"body {b} turned as it was drawn");
                Assert.That((body.linearVelocity - speed).magnitude, Is.LessThan(1e-2f), $"body {b} moves as the sway moved");
                Assert.That((body.angularVelocity - (b == 0 ? spin : Vector3.zero)).magnitude, Is.LessThan(1e-3f),
                    $"body {b} spins as it was drawn to: the root alone");
            }
            rig.Write(1);
            Assert.That((a.Hips - (pivot + offset)).magnitude, Is.LessThan(1e-3f), "nothing of the sway is left: the drawn body has not moved by waking");
        }

        [Test]
        public void SleepingSwayingAndWakingAllocateNothing()
        {
            using var a = new Afloat(6);
            Assert.That(a.Sleeps(), Is.True);
            void Sway()
            {
                for (int i = 0; i < 60; i++) a.Step();
            }
            void Wake()
            {
                a.Rig.Rouse();
                a.Rig.Sleep();
            }
            Sway();
            Wake();
            Allocations.None("a body asleep and swaying, 60 steps", Sway);
            Allocations.None("waking where it is drawn and sleeping again", Wake);
        }

        [Test]
        public void AFrontIsComingForABodyOnlyFromTheLeadBeforeItTillItsPulseIsPast()
        {
            // B488: the waves' own numbers: a front 40 units a second, its pulse 0.6 s long
            var waves = new RagdollWaves();
            var hips = Vector3.zero;
            waves.Add(new Vector3(2 * RagdollWaves.FrontSpeed, 0, 0), 500f, 20f, 10);
            bool Coming(double now) => waves.Coming(hips, 0, now, RagdollWaves.Lead);
            Assert.That(Coming(10), Is.False, "2 s away");
            Assert.That(Coming(11.3), Is.False, "0.7 s away: outside the lead");
            Assert.That(Coming(11.5), Is.True, "0.5 s away: within it");
            Assert.That(Coming(12), Is.True, "arriving");
            Assert.That(Coming(12.5), Is.True, "its pulse passing");
            Assert.That(Coming(12.7), Is.False, "its pulse past: nothing more is coming");
            Assert.That(waves.Count, Is.EqualTo(1), "the front goes on to farther bodies");
            Assert.That(waves.Coming(new Vector3(600, 0, 0), 0, 11, 5), Is.False, "a body out of its reach");
            // the body hit directly, which the front was told to pass over
            var skip = new RagdollWaves();
            skip.Add(hips, 500f, 20f, 0, skipSeed: 1);
            Assert.That(skip.Coming(hips, 1, .1f, RagdollWaves.Lead), Is.False, "passed over");
            Assert.That(skip.Coming(hips, 2, .1f, RagdollWaves.Lead), Is.True, "any other body: it comes at once");
        }

        [Test]
        public void APushersCapsulesFollowCollapsedUncollapsedAndRescaledBonesAtOnce()
        {
            // B488: a pusher reads each capsule's place once an update, and keeps how much a collapsed hidden part shrank
            // its bone (B482) until the bone's size in the world changes. A bone collapsed, un-collapsed or rescaled since the
            // update before is followed in that update, to the same place as read out in full
            using var scene = new Scene();
            var (pusher, bones, plan) = GuardRig(scene, true);
            pusher.Reach(true);
            int fore = bones.FindLastIndex(b => b.name == "forearm");
            int chest = bones.FindIndex(b => b.name == "chest");
            void Followed(string when)
            {
                pusher.Follow(true, 1);
                for (int b = 0; b < plan.Bodies.Length; b++)
                {
                    var part = pusher.Parts[b];
                    var fit = part.Fit;
                    var at = fit.position + (fit.TransformPoint(part.Centre) - fit.position) * RagdollRig.Unshrink(fit);
                    Assert.That((part.Target - at).magnitude, Is.LessThan(1e-3f), $"{when}: body {b} where its bone is");
                    Assert.That(Quaternion.Angle(part.TargetTurn, fit.rotation * part.Turn), Is.LessThan(.01f), $"{when}: body {b} turned as its bone is");
                }
            }
            Followed("as it stands");
            bones[chest].Rotate(Vector3.right, 30);
            Followed("a bone moved");
            bones[fore].localScale = Vector3.one * StateView3D.BoneDriver.HiddenScale;
            Followed("a part collapsed");
            Followed("a step on, still collapsed");
            bones[fore].localScale = Vector3.one;
            Followed("un-collapsed");
            bones[chest].parent.localScale = new Vector3(1.5f, 1.5f, 1.5f);
            Followed("rescaled");
            bones[chest].parent.localScale = Vector3.one;
            Followed("scaled back");
            pusher.Destroy();
        }
    }
}
