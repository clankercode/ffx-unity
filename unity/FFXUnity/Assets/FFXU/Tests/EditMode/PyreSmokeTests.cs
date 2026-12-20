// FFXU (lane R1b, pyreflies): the Smoke pyreflies' flight, their hook into a fiend's death and their setting.
using System;
using System.Collections.Generic;
using FFXU.Runtime;
using FFXU.Runtime.Effects.Remaster;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests
{
    public sealed class PyreSmokeTests
    {
        [SetUp] public void SetUp() => EffectReplacements.Reset();
        [TearDown] public void TearDown() => EffectReplacements.Reset();

        private static readonly Vector3 Centre = new(10, 5, -40);
        private const float Radius = 8;

        private static PyreFly Fly(int index = 3) => PyreFlight.Make(Centre, Radius, Centre + new Vector3(2, -1, 1), 1234u, index, PyreSmoke.Flies);

        [Test]
        public void AFlyStartsOnTheBodyAndRisesAway()
        {
            var f = Fly();
            Assert.That(Vector3.Distance(PyreFlight.Head(f, Centre, Radius, 0), f.Start), Is.LessThan(1e-3f), "it leaves from its body point");
            var later = PyreFlight.Head(f, Centre, Radius, 2.5f);
            Assert.That(later.y - f.Start.y, Is.GreaterThan(Radius * 0.8f), "it rises, well above the body, within its life");
            Assert.That(PyreFlight.Head(f, Centre, Radius, 1.5f).y, Is.LessThan(later.y), "and keeps rising");
            float flat = new Vector2(later.x - Centre.x, later.z - Centre.z).magnitude;
            Assert.That(flat, Is.LessThan(Radius * 3), "round the burst's axis, not off across the battle");
        }

        [Test]
        public void TheFliesOfABurstAreSpreadOut()
        {
            var delays = new List<float>();
            int clockwise = 0;
            for (int i = 0; i < PyreSmoke.Flies; i++)
            {
                var f = PyreFlight.Make(Centre, Radius, Centre, 77u, i, PyreSmoke.Flies);
                delays.Add(f.Delay);
                if (f.Omega > 0) clockwise++;
                Assert.That(f.Life, Is.InRange(2.5f, 5.5f));
                Assert.That(f.Hue, Is.InRange(0f, 1f));
            }
            for (int i = 1; i < delays.Count; i++) Assert.That(delays[i], Is.GreaterThan(delays[i - 1]), "they leave one after another");
            Assert.That(delays[delays.Count - 3] - delays[0], Is.InRange(0.8f, 1.6f), "over about a second, as the game's do");
            Assert.That(delays[delays.Count - 1] - delays[0], Is.LessThan(2.6f), "the last two a little later");
            float least = 9, most = 0;
            for (int i = 1; i < delays.Count - 2; i++) { least = Mathf.Min(least, delays[i] - delays[i - 1]); most = Mathf.Max(most, delays[i] - delays[i - 1]); }
            Assert.That(most, Is.GreaterThan(least * 1.8f), "not evenly");
            Assert.That(clockwise, Is.InRange(1, PyreSmoke.Flies - 1), "some turn each way");
        }

        [TestCase(-5f, 12)]
        [TestCase(0f, 12)]
        [TestCase(6f, 12)]
        [TestCase(8.14f, 12)]
        [TestCase(10f, 12)]
        [TestCase(14f, 28)]
        [TestCase(18f, 44)]
        [TestCase(23f, 64)]
        [TestCase(24.4f, 69)]
        [TestCase(56.5f, 198)]
        [TestCase(57f, 200)]
        [TestCase(200f, 200)]
        [TestCase(1e38f, 200)]
        [TestCase(float.MaxValue, 200)]
        [TestCase(float.NaN, 12)]
        [TestCase(float.PositiveInfinity, 200)]
        [TestCase(float.NegativeInfinity, 12)]
        public void TheBodyRadiusSetsTheFlyCount(float radius, int expected) =>
            Assert.That(PyreSmoke.CountForRadius(radius), Is.EqualTo(expected));

        [Test]
        public void BodySamplerBulkRadiusIgnoresThinFinsAndScalesBosses()
        {
            var go = new GameObject("BodySamplerBulkTest");
            var finnedMesh = new Mesh();
            var bossMesh = new Mesh();
            try
            {
                // Small torso (200 vertices on a radius-6 sphere) + thin outstretched fins/tail/spear (56 vertices at r=26).
                var finnedVerts = new Vector3[256];
                for (int i = 0; i < 200; i++)
                {
                    float a = i * 2.3999632f;
                    float y = 1f - 2f * (i + 0.5f) / 200f;
                    float r = Mathf.Sqrt(Mathf.Max(0f, 1f - y * y));
                    finnedVerts[i] = new Vector3(Mathf.Cos(a) * r, y, Mathf.Sin(a) * r) * 6f;
                }
                for (int i = 200; i < 256; i++)
                {
                    float t = (i - 200) / 55f;
                    finnedVerts[i] = (i & 1) == 0 ? new Vector3(0f, 8f + 18f * t, -6f - 18f * t) : new Vector3(6f + 18f * t, -6f - 12f * t, 6f + 16f * t);
                }
                finnedMesh.vertices = finnedVerts;

                var mf = go.AddComponent<MeshFilter>();
                var mr = go.AddComponent<MeshRenderer>();
                mf.sharedMesh = finnedMesh;
                var inst = new ClassicLibrary.Instance(go);
                inst.Parts.Add(new ClassicLibrary.Part(mr, finnedMesh, default, 0, 0));

                var sampler = new BodySampler();
                var pts = new Vector3[PyreSmoke.Points];
                int n = sampler.Sample(inst, pts, 123u);
                Assert.That(n, Is.EqualTo(PyreSmoke.Points));
                Assert.That(sampler.Radius, Is.GreaterThan(20f), "AABB half-diagonal is inflated by thin fins/tail");
                Assert.That(sampler.BulkRadius, Is.LessThan(10f), "median bulk radius stays near the small torso");
                Assert.That(PyreSmoke.CountForRadius(sampler.BulkRadius), Is.EqualTo(PyreSmoke.Flies), "small finned fiends release the small count, not near-boss counts");

                // Bulky boss (256 vertices across a radius-40 shell).
                var bossVerts = new Vector3[256];
                for (int i = 0; i < 256; i++)
                {
                    float a = i * 2.3999632f;
                    float y = 1f - 2f * (i + 0.5f) / 256f;
                    float r = Mathf.Sqrt(Mathf.Max(0f, 1f - y * y));
                    bossVerts[i] = new Vector3(Mathf.Cos(a) * r, y, Mathf.Sin(a) * r) * 40f;
                }
                bossMesh.vertices = bossVerts;
                mf.sharedMesh = bossMesh;
                var bossInst = new ClassicLibrary.Instance(go);
                bossInst.Parts.Add(new ClassicLibrary.Part(mr, bossMesh, default, 0, 0));
                int nb = sampler.Sample(bossInst, pts, 456u);
                Assert.That(nb, Is.EqualTo(PyreSmoke.Points));
                Assert.That(sampler.BulkRadius, Is.GreaterThan(36f), "bulky boss keeps its large bulk radius");
                Assert.That(PyreSmoke.CountForRadius(sampler.BulkRadius), Is.GreaterThanOrEqualTo(100),
                    "a bulky boss releases a swarm of 100-200 (B581), not the old 64");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(finnedMesh);
                UnityEngine.Object.DestroyImmediate(bossMesh);
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void TheBodyOpacityFollowsTheGamesActorAlpha()
        {
            var current = new FFXU.Api.Actor { Alpha = .25f };
            var previous = new FFXU.Api.Actor { Alpha = .75f };
            Assert.That(ActorFader.Opacity(current, previous, .5f, false), Is.EqualTo(.5f).Within(1e-5f));
            Assert.That(ActorFader.Opacity(current, previous, 1f, true), Is.EqualTo(.25f), "a cut uses the current update");
            current.Alpha = 2f;
            Assert.That(ActorFader.Opacity(current, null, 0f, false), Is.EqualTo(1f), "the game's alpha stays in range");
        }

        [Test]
        public void ABodyAtZeroActorAlphaIsNotDrawn()
        {
            var actor = new FFXU.Api.Actor { Drawn = true, Alpha = 1f };
            actor.World[0] = 1f;
            Assert.That(GameStateView.Drawn(actor), Is.True);
            actor.Alpha = 0f;
            Assert.That(GameStateView.Drawn(actor), Is.False);
        }

        [Test]
        public void ActorFaderDestroysClonedMaterialsOnRestoreRootSwitchAndDispose()
        {
            var shader = Shader.Find("FFXU/Classic/Character");
            Assert.That(shader, Is.Not.Null, "FFXU/Classic/Character shader is in Resources");
            var original = new Material(shader) { name = "test-char" };
            var goA = new GameObject("ActorFaderTestA");
            var goB = new GameObject("ActorFaderTestB");
            var fader = new ActorFader();
            try
            {
                var rA = goA.AddComponent<MeshRenderer>();
                rA.sharedMaterial = original;
                var rB = goB.AddComponent<MeshRenderer>();
                rB.sharedMaterial = original;
                var instA = new ClassicLibrary.Instance(goA);
                var instB = new ClassicLibrary.Instance(goB);

                // Fade below 1: clones material, leaves original untouched.
                fader.Apply(instA, 0.5f);
                Assert.That(fader.CloneCount, Is.EqualTo(1));
                var cloneA = rA.sharedMaterial;
                Assert.That(cloneA, Is.Not.SameAs(original));
                Assert.That(cloneA.GetFloat("_ActorAlpha"), Is.EqualTo(0.5f).Within(1e-5f));

                // Returning to opaque restores original AND destroys the clone immediately.
                fader.Apply(instA, 1f);
                Assert.That(fader.CloneCount, Is.EqualTo(0));
                Assert.That(rA.sharedMaterial, Is.SameAs(original));
                Assert.That(cloneA == null, Is.True, "clone destroyed on restore");

                // Switching to a different root destroys the previous root's clone instead of leaking it.
                fader.Apply(instA, 0.4f);
                var cloneA2 = rA.sharedMaterial;
                fader.Apply(instB, 0.3f);
                Assert.That(cloneA2 == null, Is.True, "old root's clone destroyed on root switch");
                Assert.That(rA.sharedMaterial, Is.SameAs(original));
                Assert.That(fader.CloneCount, Is.EqualTo(1));
                var cloneB = rB.sharedMaterial;

                // Disposing mid-fade restores original AND destroys the clone.
                fader.Dispose();
                Assert.That(fader.CloneCount, Is.EqualTo(0));
                Assert.That(rB.sharedMaterial, Is.SameAs(original));
                Assert.That(cloneB == null, Is.True, "clone destroyed on Dispose");
            }
            finally
            {
                fader.Dispose();
                UnityEngine.Object.DestroyImmediate(goA);
                UnityEngine.Object.DestroyImmediate(goB);
                UnityEngine.Object.DestroyImmediate(original);
            }
        }

        [Test]
        public void ABiggerBurstSpreadsItsReleaseOverLonger()
        {
            const uint seed = 4242u;
            float small = PyreFlight.LeaveAt(seed, 11, PyreSmoke.Flies);
            float big = PyreFlight.LeaveAt(seed, 63, PyreFlight.StretchCap);
            Assert.That(big, Is.GreaterThan(small * 1.8f), "many more flies leave over a longer release");
            float ordinary = PyreFlight.LeaveAt(seed, 0, PyreSmoke.Flies);
            float scaled = PyreFlight.LeaveAt(seed, 0, PyreFlight.StretchCap);
            Assert.That(ordinary, Is.EqualTo(0.06f).Within(1e-6f), "the first of the approved dozen still leaves at 0.06 s");
            Assert.That(scaled / ordinary, Is.EqualTo(Mathf.Sqrt(PyreFlight.StretchCap / (float)PyreSmoke.Flies)).Within(1e-4f),
                "the same gap pattern, stretched by sqrt(count / 12)");
            // B581: past the old cap a bigger swarm leaves denser over the same time, not for five seconds
            float huge = PyreFlight.LeaveAt(seed, PyreSmoke.MaxFlies - 3, PyreSmoke.MaxFlies);
            Assert.That(PyreFlight.LeaveAt(seed, 0, PyreSmoke.MaxFlies), Is.EqualTo(scaled).Within(1e-6f), "stretch capped at 64");
            Assert.That(huge, Is.LessThan(3.2f), "the main swarm of 200 is out within about three seconds");
        }

        [Test]
        public void EightSimultaneousBigDeathsKeepTheNewestWithinTheSharedCap()
        {
            var smoke = new PyreSmoke(null);
            try
            {
                // Eight simultaneous big deaths at the exact same time: oldest-first tie-breaking by start order
                // must never end a burst that just started, even after slot 0 is reused.
                for (int i = 0; i < PyreSmoke.Bursts; i++)
                    smoke.Play(new Vector3(i * 20, 0, 0), 40, (uint)(500 + i), 0, 0);
                Assert.That(smoke.Started, Is.EqualTo(PyreSmoke.Bursts));
                int each = PyreSmoke.CountForRadius(40);
                Assert.That(smoke.LastFlyCount, Is.EqualTo(each));
                int maxBursts = PyreSmoke.MaxBurstFlies / each;
                Assert.That(smoke.Showing, Is.EqualTo(maxBursts), "oldest bursts ended early when new big deaths arrived");
                Assert.That(smoke.ActiveFlies, Is.EqualTo(maxBursts * each));
                Assert.That(smoke.ActiveFlies, Is.LessThanOrEqualTo(PyreSmoke.MaxBurstFlies));
                var seeds = new List<uint>();
                smoke.ActiveSeedsForTest(seeds);
                seeds.Sort();
                var expected = new List<uint>();
                for (int i = PyreSmoke.Bursts - maxBursts; i < PyreSmoke.Bursts; i++) expected.Add((uint)(500 + i));
                Assert.That(seeds, Is.EqualTo(expected), "the newest bursts always survive; oldest-first never evicts a burst that just started");
            }
            finally { smoke.Dispose(); }
        }

        [Test]
        public void TheSameBurstIsTheSameEveryTime()
        {            var a = Fly(5); var b = Fly(5);
            Assert.That(PyreFlight.Head(a, Centre, Radius, 1.7f), Is.EqualTo(PyreFlight.Head(b, Centre, Radius, 1.7f)));
            Assert.That(PyreFlight.Make(Centre, Radius, Centre, 1u, 0, 12).Hue, Is.Not.EqualTo(PyreFlight.Make(Centre, Radius, Centre, 2u, 0, 12).Hue), "another death, other flies");
        }

        [Test]
        public void TheTrailIsTheSamePictureAtAnyFrameRate()
        {
            // the trail's points are where the smoke was made: one frame later (whatever its length), every point
            // between the head and the tail is one of the same points, not a point slid along
            var a = new float[PyreFlight.MaxSamples]; var b = new float[PyreFlight.MaxSamples];
            foreach (float dt in new[] { 1f / 30, 1f / 60, 1f / 144, 0.3f * PyreFlight.Step, 1.7f * PyreFlight.Step })
                for (float age = 1.37f; age < 2.6f; age += 0.31f)
                {
                    int n = PyreFlight.TrailAges(age, 4f, a), m = PyreFlight.TrailAges(age + dt, 4f, b);
                    var made = new HashSet<long>();
                    for (int i = 1; i < n - 1; i++) made.Add((long)Math.Round(a[i] / PyreFlight.Step));
                    for (int j = 1; j < m - 1; j++)
                    {
                        Assert.That(b[j] / PyreFlight.Step, Is.EqualTo(Math.Round(b[j] / PyreFlight.Step)).Within(1e-3), $"a whole step at {age}+{dt}");
                        long k = (long)Math.Round(b[j] / PyreFlight.Step);
                        // every point the later trail shares with the earlier one's span is the same point
                        if (b[j] < a[0] - 1e-4f && b[j] > a[n - 1] + 1e-4f) Assert.That(made, Does.Contain(k), $"point {k} kept from {age} to {age}+{dt}");
                    }
                }
            // and the same game time reached in float frame steps of 30, 60 and 144 fps (as the effect clock sums them)
            int[] fps = { 30, 60, 144 };
            var first = new float[PyreFlight.MaxSamples]; int count = -1;
            foreach (int f in fps)
            {
                float age = 0;
                for (int i = 0; i < f * 2; i++) age += 1f / f;
                int n = PyreFlight.TrailAges(age, 4f, a);
                if (count < 0) { count = n; System.Array.Copy(a, first, n); continue; }
                Assert.That(n, Is.EqualTo(count), $"{f} fps");
                for (int i = 1; i < n - 1; i++) Assert.That(a[i], Is.EqualTo(first[i]).Within(1e-5f), $"point {i} at {f} fps");
            }
        }

        [Test]
        public void TheTrailGoesFromTheLightBackOneSecond()
        {
            var ages = new float[PyreFlight.MaxSamples];
            int n = PyreFlight.TrailAges(2.5f, 4f, ages);
            Assert.That(ages[0], Is.EqualTo(2.5f), "it starts at the light");
            Assert.That(ages[n - 1], Is.EqualTo(2.5f - PyreFlight.History).Within(1e-5f), "and reaches back its whole history");
            for (int i = 1; i < n; i++) Assert.That(ages[i], Is.LessThan(ages[i - 1]), "newest first, no point twice");
            for (int i = 1; i < n - 1; i++)
                Assert.That(ages[i] / PyreFlight.Step, Is.EqualTo(Mathf.Round(ages[i] / PyreFlight.Step)).Within(1e-3f), "the points between are at whole steps");
            Assert.That(n, Is.LessThanOrEqualTo(PyreFlight.MaxSamples));
            // young: the trail reaches back to the start only
            n = PyreFlight.TrailAges(0.1f, 4f, ages);
            Assert.That(ages[n - 1], Is.EqualTo(0f));
            // gone out: the smoke stays, ending where the light went out, then is gone a history later
            n = PyreFlight.TrailAges(4.5f, 4f, ages);
            Assert.That(ages[0], Is.EqualTo(4f));
            Assert.That(PyreFlight.TrailAges(4f + PyreFlight.History + 0.01f, 4f, ages), Is.LessThan(2), "nothing left");
            Assert.That(PyreFlight.TrailAges(0f, 4f, ages), Is.EqualTo(0), "nothing before it leaves");
        }

        [Test]
        public void SmokeStaysWhereItWasLeftAndDrifts()
        {
            var f = Fly();
            var made = PyreFlight.Smoke(f, Centre, Radius, 1.0f, 1.0f);
            Assert.That(Vector3.Distance(made, PyreFlight.Head(f, Centre, Radius, 1.0f)), Is.LessThan(1e-4f), "it is made where the light is");
            var later = PyreFlight.Smoke(f, Centre, Radius, 1.0f, 1.5f);
            Assert.That(later.y, Is.GreaterThan(made.y), "and rises after");
            Assert.That(Vector3.Distance(later, made), Is.LessThan(Radius * 0.3f), "slowly: smoke, not another light");
        }

        [Test]
        public void ALightComesUpQuicklyAndFadesAtItsEnd()
        {
            var f = Fly();
            Assert.That(PyreFlight.Light(f, -0.1f), Is.EqualTo(0));
            Assert.That(PyreFlight.Light(f, 0.1f), Is.InRange(0.05f, 0.6f), "it blooms in, no pop");
            Assert.That(PyreFlight.Light(f, 0.5f), Is.EqualTo(1).Within(1e-4f));
            Assert.That(PyreFlight.Light(f, f.Life - 0.3f), Is.InRange(0.01f, 0.9f));
            Assert.That(PyreFlight.Light(f, f.Life + 0.01f), Is.EqualTo(0));
            Assert.That(PyreFlight.End(f), Is.EqualTo(f.Delay + f.Life + PyreFlight.History));
        }

        [Test]
        public void SmokeIsForAFiendsDeathOnly()
        {
            Assert.That(PyreSmoke.IsFiendDeath(Death(0x14)), Is.True, "the first fiend");
            Assert.That(PyreSmoke.IsFiendDeath(Death(0x1b)), Is.True);
            Assert.That(PyreSmoke.IsFiendDeath(Death(0x00)), Is.False, "a party member's death keeps the game's effect");
            Assert.That(PyreSmoke.IsFiendDeath(Death(0x13)), Is.False);
            var smoke = new PyreSmoke(null);
            Assert.That(smoke.Accepts(Death(0x02)), Is.False);
            Assert.That(smoke.Describe(), Is.EqualTo("not used yet"), "a party member's death never looks for the shader");
            smoke.Dispose();
        }

        // Lane B160: the game's death pattern (the event's kind) and the part it played decide it, as the traces showed:
        // a Dinonix (pattern 3, part 0x2a) fades with pyreflies; a Worker (pattern 4, part 0x2b) is a machina.
        [Test]
        public void SmokeFollowsTheGamesDeathKind()
        {
            Assert.That(PyreSmoke.IsFiendDeath(Death(0x14, kind: 3, part: 0x2a)), Is.True, "a fiend's fade (Dinonix)");
            Assert.That(PyreSmoke.IsFiendDeath(Death(0x14, kind: 4, part: 0x2b)), Is.False, "a machina (Worker) keeps the game's");
            Assert.That(PyreSmoke.IsFiendDeath(Death(0x14, kind: 5, part: 0x2c)), Is.False, "the Mech series and Defenders");
            Assert.That(PyreSmoke.IsFiendDeath(Death(0x14, kind: 8, part: 0x2c)), Is.False, "the YAT/YKT");
            Assert.That(PyreSmoke.IsFiendDeath(Death(0x14, kind: 2, part: 0x29)), Is.False, "the monks and guardians");
            Assert.That(PyreSmoke.IsFiendDeath(Death(0x14, kind: 7, part: 0x39)), Is.False, "a shattering");
            Assert.That(PyreSmoke.IsFiendDeath(Death(0x14, kind: 1, part: 0)), Is.True, "a boss's own end (native fallback)");
            Assert.That(PyreSmoke.IsFiendDeath(Death(0x14, kind: 3, part: 0)), Is.True);
            Assert.That(PyreSmoke.IsFiendDeath(Death(0x14, kind: 4, part: 0)), Is.False);
            Assert.That(PyreSmoke.IsFiendDeath(Death(0x14, kind: 0, part: 0)), Is.False);
            var smoke = new PyreSmoke(null);
            EffectReplacements.Register(EffectReplacements.DeathKey, smoke, RemasterRuntime.PyrefliesSetting);
            EffectReplacements.SetEnabled(RemasterRuntime.PyrefliesSetting, true);
            var machina = Death(0x15, serial: 400, kind: 4, part: 0x2b);
            Assert.That(EffectReplacements.Take(machina, "/btlmap/x/"), Is.Null, "nothing takes a machina's death");
            Assert.That(EffectReplacements.Skips(null, (4u << 24) | (400u << 8) | 7u), Is.False, "its classic draws stay");
            smoke.Dispose();
        }

        [Test]
        public void ADeathIsTakenByTheSmokeAndItsClassicDrawsAreSkipped()
        {
            Assert.That(PyreSmoke.Available, Is.True, "Effects/Resources/FfxuPyreSmoke.shader is in the project and compiles");
            var smoke = new PyreSmoke(null);
            EffectReplacements.Register(EffectReplacements.DeathKey, smoke, RemasterRuntime.PyrefliesSetting);
            var e = Death(0x15, serial: 300);
            Assert.That(EffectReplacements.Take(e, "/btlmap/x/"), Is.SameAs(smoke));
            Assert.That(EffectReplacements.Skips(null, (4u << 24) | (300u << 8) | 7u), Is.True, "the death's own draws are skipped");
            // the Classic setting: the game's own
            EffectReplacements.SetEnabled(RemasterRuntime.PyrefliesSetting, false);
            Assert.That(EffectReplacements.Take(Death(0x15, serial: 301), "/btlmap/x/"), Is.Null);
            Assert.That(EffectReplacements.Skips(null, (4u << 24) | (301u << 8)), Is.False);
        }

        [Test]
        public void ADeathStartsABurstThatEndsInItsOwnTime()
        {
            var smoke = new PyreSmoke(null);
            try
            {
                // no camera (the tests'): nothing is drawn, the burst still runs on the game's clock
                smoke.OnEvent(Death(0x14, serial: 9), new EffectContext(0, 0, null, null, true, null, Matrix4x4.identity));
                Assert.That(smoke.Started, Is.EqualTo(1));
                Assert.That(smoke.Showing, Is.EqualTo(1));
                Assert.That(smoke.FromBody, Is.EqualTo(0), "no model: from round the event's place");
                var tick = new EffectContext(1f / 30, 0, null, null, true, null, Matrix4x4.identity);
                // paused: nothing moves, nothing ends
                var still = new EffectContext(0, 0, null, null, true, null, Matrix4x4.identity);
                for (int i = 0; i < 1000; i++) smoke.Tick(null, still);
                Assert.That(smoke.Showing, Is.EqualTo(1));
                int frames = 0;
                while (smoke.Showing > 0 && frames < 30 * 10) { smoke.Tick(null, tick); frames++; }
                Assert.That(frames / 30f, Is.InRange(3.5f, 8f), "it lasts about as long as the game's own");
                FFXU.Tests.Allocations.None("a burst's frame", () => { smoke.Play(Vector3.zero, 9, 5, 0, 1); smoke.Tick(null, tick); smoke.Kill(); });
            }
            finally { smoke.Dispose(); }
        }

        [Test]
        public void ABigDeathBuildsAllItsFlies()
        {
            Assert.That(PyreSmoke.Available, Is.True, "Effects/Resources/FfxuPyreSmoke.shader is in the project and compiles");
            var go = new GameObject("PyreSmokeTests big camera");
            var smoke = new PyreSmoke(null);
            try
            {
                var camera = go.AddComponent<Camera>();
                camera.transform.SetPositionAndRotation(new Vector3(0, 0, -100), Quaternion.identity);
                smoke.Play(Vector3.zero, 18, 991u, 0, 2.5f);
                smoke.Tick(null, new EffectContext(1f / 60, 0, null, camera, true, null, Matrix4x4.identity));
                Assert.That(smoke.LastFlyCount, Is.EqualTo(PyreSmoke.CountForRadius(18)));
                Assert.That(smoke.MostLights, Is.GreaterThan(PyreSmoke.Flies), "the mesh build walks the big burst's whole array");
                Assert.That(smoke.Vertices, Is.LessThanOrEqualTo(PyreSmoke.MaxVertices));
                Assert.That(smoke.Indices, Is.LessThanOrEqualTo(PyreSmoke.MaxIndices));
            }
            finally { smoke.Dispose(); UnityEngine.Object.DestroyImmediate(go); }
        }

        [Test]
        public void EightDeathsAtOnceAreBuiltWholeWithoutGarbage()
        {
            Assert.That(PyreSmoke.MaxVertices, Is.LessThanOrEqualTo(65535), "16-bit indices");
            var go = new GameObject("PyreSmokeTests camera");
            var smoke = new PyreSmoke(null);
            try
            {
                var camera = go.AddComponent<Camera>();
                camera.transform.SetPositionAndRotation(new Vector3(0, 0, -80), Quaternion.identity);
                var tick = new EffectContext(1f / 60, 0, null, camera, true, null, Matrix4x4.identity);
                // eight deaths at once, each in its flash, then each light out with its longest trail: the mesh holds
                // every primitive (a flash, twelve lights, twelve full trails a death; Quad and Trail drop what does not fit)
                for (int k = 0; k < PyreSmoke.Bursts; k++) smoke.Play(new Vector3(k * 20 - 70, -10, 0), 9, (uint)(k * 7919 + 3), 0, 0.2f);
                smoke.Tick(null, tick);
                int flash = smoke.Vertices;
                Assert.That(flash, Is.GreaterThan(PyreSmoke.Bursts * 4), "flashes and first lights");
                smoke.Kill();
                for (int k = 0; k < PyreSmoke.Bursts; k++) smoke.Play(new Vector3(k * 20 - 70, -10, 0), 9, (uint)(k * 7919 + 3), 0, 2.6f);
                smoke.Tick(null, tick);
                int full = PyreSmoke.Bursts * PyreSmoke.Flies * 4;
                Assert.That(smoke.Vertices, Is.GreaterThan(full + PyreSmoke.Bursts * PyreSmoke.Flies * 2 * (PyreFlight.MaxSamples - 4)), "every light and every trail");
                Assert.That(smoke.Vertices, Is.LessThanOrEqualTo(PyreSmoke.MaxVertices));
                Assert.That(smoke.Indices, Is.LessThanOrEqualTo(PyreSmoke.MaxIndices));
                Assert.That(smoke.MostLights, Is.EqualTo(PyreSmoke.Bursts * PyreSmoke.Flies), "no light left out");
                // the whole frame, mesh build and upload included, allocates nothing
                FFXU.Tests.Allocations.None("eight bursts' frame", () => smoke.Tick(null, tick));
            }
            finally { smoke.Dispose(); UnityEngine.Object.DestroyImmediate(go); }
        }

        [Test]
        public void TheMenuSaysWhatIsDrawn()
        {
            var settings = new UserSettings();
            Assert.That(PyreflyLook.Label(settings, null, false), Is.EqualTo("Smoke"));
            settings.ClassicPyreflies = true;
            Assert.That(PyreflyLook.Label(settings, null, false), Is.EqualTo("Classic"));
            Assert.That(PyreflyLook.Label(settings, true, false), Is.EqualTo("Smoke (this run)"));
            Assert.That(PyreflyLook.Label(settings, true, true), Is.EqualTo("Classic (Classic look)"), "the Classic look draws the game's own, whatever --pyreflies says");
        }

        [TestCase(null, false, ExpectedResult = null)]
        [TestCase(null, true, ExpectedResult = false)]
        [TestCase("smoke", true, ExpectedResult = true)]
        [TestCase("classic", false, ExpectedResult = false)]
        [TestCase("on", false, ExpectedResult = true)]
        [TestCase("off", false, ExpectedResult = false)]
        [TestCase("sparkles", false, ExpectedResult = null)]
        public bool? TheCommandLineSetsThePyreflies(string arg, bool forceClassic) => PyreflyLook.Override(arg, forceClassic);

        [Test]
        public void SmokeIsTheDefaultUnderTheRemasteredLookAndClassicUnderTheClassicLook()
        {
            var settings = new UserSettings();
            Assert.That(settings.ClassicPyreflies, Is.False, "the setting's default");
            Assert.That(PyreflyLook.Smoke(settings, null), Is.True, "Remastered: Smoke");
            Assert.That(PyreflyLook.Smoke(settings, PyreflyLook.Override(null, forceClassic: true)), Is.False, "--look=classic: Classic");
            settings.ClassicPyreflies = true;
            Assert.That(PyreflyLook.Smoke(settings, null), Is.False, "the player's Classic");
            Assert.That(PyreflyLook.Smoke(settings, true), Is.True, "--pyreflies=smoke wins for the run");
            // and the Classic look switches the recreated effects off whatever the setting is
            Assert.That(RemasterRuntime.Effective(true, forceClassic: true), Is.False);
            var json = JsonUtility.ToJson(settings);
            Assert.That(json, Does.Contain("\"ClassicPyreflies\": true").Or.Contain("\"ClassicPyreflies\":true"), "it is saved with the settings");
        }

        [Test]
        public void PlacedFliesBuildTrailAndLightMeshWithZeroAllocations()
        {
            Assert.That(PyreSmoke.BurstMaxVertices + PyreSmoke.PlacedMaxVertices, Is.EqualTo(PyreSmoke.MaxVertices));
            Assert.That(PyreSmoke.MaxVertices, Is.LessThanOrEqualTo(65535), "16-bit indices");
            var go = new GameObject("PyreSmokeTests placed camera");
            var smoke = new PyreSmoke(null);
            try
            {
                var camera = go.AddComponent<Camera>();
                camera.transform.SetPositionAndRotation(new Vector3(0, 5, -50), Quaternion.identity);
                var tick = new EffectContext(1f / 60f, 0, null, camera, true, null, Matrix4x4.identity);

                var handles = new PyreSmoke.PlacedFlyHandle[6];
                for (int i = 0; i < handles.Length; i++)
                {
                    handles[i] = smoke.SpawnPlaced(
                        new Vector3(-10 + i * 4f, 4f, 0f),
                        light: 0.85f,
                        scale: 1.5f,
                        seed: (uint)(100 + i * 37),
                        history: 0.8f,
                        group: 0x15D,
                        heroBoost: i == 0 ? 1.25f : 1f);
                    Assert.That(handles[i].IsValid, Is.True);
                }

                // Seed mid-life trail on fly 0 and confirm immediate trail + light geometry before any dt step.
                var seedPts = new Vector3[8];
                for (int k = 0; k < seedPts.Length; k++)
                    seedPts[k] = new Vector3(-10f - k * 0.4f, 4f - k * 0.2f, 0f);
                smoke.SeedPlacedTrail(handles[0], seedPts, seedPts.Length, 0.85f, 0.6f);
                smoke.FlushForTest(camera, gamma: true);

                Assert.That(smoke.PlacedShowing, Is.EqualTo(6));
                Assert.That(smoke.Showing, Is.EqualTo(0), "placed flies must not affect death burst Showing");
                Assert.That(smoke.Started, Is.EqualTo(0), "placed flies must not affect death burst Started");
                Assert.That(smoke.FromBody, Is.EqualTo(0), "placed flies must not affect death burst FromBody");
                Assert.That(smoke.Vertices, Is.GreaterThan(handles.Length * 4), "seeded trail plus light quads");
                Assert.That(smoke.Indices, Is.GreaterThan(handles.Length * 6));
                Assert.That(smoke.Vertices, Is.LessThanOrEqualTo(PyreSmoke.MaxVertices));
                Assert.That(smoke.Indices, Is.LessThanOrEqualTo(PyreSmoke.MaxIndices));

                // Advance all placed flies along smooth curves.
                float t = 0f;
                for (int step = 0; step < 30; step++)
                {
                    t += 1f / 60f;
                    smoke.Tick(null, tick);
                    for (int i = 0; i < handles.Length; i++)
                    {
                        var pos = new Vector3(-10 + i * 4f + Mathf.Sin(t * 2f + i) * 2f, 4f + t * 3f, Mathf.Cos(t * 1.5f + i));
                        smoke.UpdatePlaced(handles[i], pos, 0.85f, 1.5f, 1f / 60f);
                    }
                    smoke.FlushForTest(camera, gamma: true);
                }
                Assert.That(smoke.Vertices, Is.GreaterThan(handles.Length * 16), "all placed flies grew smoke ribbons");

                // Steady-state update + tick + mesh build/upload must allocate zero GC memory.
                FFXU.Tests.Allocations.None("placed flies steady-state frame", () =>
                {
                    t += 1f / 60f;
                    smoke.Tick(null, tick);
                    for (int i = 0; i < handles.Length; i++)
                    {
                        var pos = new Vector3(-10 + i * 4f + Mathf.Sin(t * 2f + i) * 2f, 4f + t * 3f, Mathf.Cos(t * 1.5f + i));
                        smoke.UpdatePlaced(handles[i], pos, 0.85f, 1.5f, 1f / 60f);
                    }
                    smoke.NotePlacedContext(camera, gamma: true);
                    smoke.FlushForTest(camera, gamma: true);
                });
            }
            finally { smoke.Dispose(); UnityEngine.Object.DestroyImmediate(go); }
        }

        [Test]
        public void PlacedFlyFixedStepTrailFreezesOnPauseReleasesCleanlyAndCullsBehindCamera()
        {
            var go = new GameObject("PyreSmokeTests pause camera");
            var smoke = new PyreSmoke(null);
            try
            {
                var camera = go.AddComponent<Camera>();
                camera.transform.SetPositionAndRotation(new Vector3(0, 0, -40), Quaternion.identity);
                var stepCtx = new EffectContext(1f / 60f, 0, null, camera, true, null, Matrix4x4.identity);
                var pauseCtx = new EffectContext(0f, 0, null, camera, true, null, Matrix4x4.identity);

                var h = smoke.SpawnPlaced(new Vector3(0, 0, 0), 0.9f, 1.6f, 42u, history: 0.75f, group: 7);
                for (int i = 1; i <= 30; i++)
                {
                    smoke.Tick(null, stepCtx);
                    smoke.UpdatePlaced(h, new Vector3(i * 0.15f, i * 0.08f, 0f), 0.9f, 1.6f, 1f / 60f);
                }
                smoke.FlushForTest(camera, gamma: true);

                var pos0 = new List<Vector3>(); var a0 = new List<Vector4>(); var b0 = new List<Vector4>(); var c0 = new List<Vector2>(); var idx0 = new List<ushort>();
                var pos1 = new List<Vector3>(); var a1 = new List<Vector4>(); var b1 = new List<Vector4>(); var c1 = new List<Vector2>(); var idx1 = new List<ushort>();
                smoke.SnapshotMeshForTest(pos0, a0, b0, c0, idx0);
                Assert.That(pos0.Count, Is.GreaterThan(10));

                // Pause (dt == 0): repeated ticks/updates keep the mesh bit-for-bit frozen.
                for (int i = 0; i < 10; i++)
                {
                    smoke.Tick(null, pauseCtx);
                    smoke.UpdatePlaced(h, new Vector3(30 * 0.15f, 30 * 0.08f, 0f), 0.9f, 1.6f, 0f);
                    smoke.FlushForTest(camera, gamma: true);
                }
                smoke.SnapshotMeshForTest(pos1, a1, b1, c1, idx1);
                Assert.That(pos1, Is.EqualTo(pos0), "positions freeze when paused");
                Assert.That(a1, Is.EqualTo(a0), "ribbon attributes freeze when paused");
                Assert.That(b1, Is.EqualTo(b0));
                Assert.That(c1, Is.EqualTo(c0));
                Assert.That(idx1, Is.EqualTo(idx0));

                // ReleasePlaced smoothly fades light and dissolves trail, then frees the slot.
                smoke.ReleasePlaced(h);
                smoke.Tick(null, stepCtx);
                Assert.That(smoke.PlacedShowing, Is.EqualTo(1), "released fly stays alive while fading");
                var tick30 = new EffectContext(1f / 30f, 0, null, camera, true, null, Matrix4x4.identity);
                int frames = 0;
                while (smoke.PlacedShowing > 0 && frames < 120) { smoke.Tick(null, tick30); frames++; }
                Assert.That(smoke.PlacedShowing, Is.EqualTo(0), "released fly deactivates after fade + history");
                Assert.That(frames / 30f, Is.InRange(0.75f, 1.5f));

                // Fly behind the camera emits zero geometry.
                smoke.SpawnPlaced(new Vector3(0, 0, -60), 1.0f, 2.0f, 99u, history: 0.75f, group: 7);
                smoke.FlushForTest(camera, gamma: true);
                Assert.That(smoke.Vertices, Is.EqualTo(0), "behind-camera placed fly is culled");
                Assert.That(smoke.Indices, Is.EqualTo(0));
            }
            finally { smoke.Dispose(); UnityEngine.Object.DestroyImmediate(go); }
        }

        [Test]
        public void ClearPlacedPreservesActiveDeathBurstsAndDeathBurstOutputIsIdentical()
        {
            var go = new GameObject("PyreSmokeTests invariance camera");
            var baseline = new PyreSmoke(null);
            var combined = new PyreSmoke(null);
            try
            {
                var camera = go.AddComponent<Camera>();
                camera.transform.SetPositionAndRotation(new Vector3(0, 5, -75), Quaternion.identity);
                var tick = new EffectContext(1f / 60f, 0, null, camera, true, null, Matrix4x4.identity);

                // Baseline: death burst alone.
                baseline.Play(new Vector3(4, 2, 0), 9f, 7777u, 0, 1.4f);
                baseline.Tick(null, tick);
                var basePos = new List<Vector3>(); var baseA = new List<Vector4>(); var baseB = new List<Vector4>(); var baseC = new List<Vector2>(); var baseIdx = new List<ushort>();
                baseline.SnapshotMeshForTest(basePos, baseA, baseB, baseC, baseIdx);
                Assert.That(basePos.Count, Is.GreaterThan(100));

                // Combined: exact same death burst + placed flies in two groups.
                combined.Play(new Vector3(4, 2, 0), 9f, 7777u, 0, 1.4f);
                var h1 = combined.SpawnPlaced(new Vector3(-12, 8, 5), 0.9f, 1.5f, 11u, group: 0x15D);
                var h2 = combined.SpawnPlaced(new Vector3(12, 8, 5), 0.9f, 1.5f, 22u, group: 0x200);
                combined.UpdatePlaced(h1, new Vector3(-11.5f, 8.2f, 5f), 0.9f, 1.5f, 1f / 60f);
                combined.UpdatePlaced(h2, new Vector3(12.5f, 8.2f, 5f), 0.9f, 1.5f, 1f / 60f);
                combined.FlushForTest(camera, gamma: true);
                Assert.That(combined.PlacedShowing, Is.EqualTo(2));
                Assert.That(combined.Vertices, Is.GreaterThan(basePos.Count), "placed flies add geometry alongside burst");

                // ClearPlaced(0x15D) removes only group 0x15D; group 0x200 and the death burst stay alive.
                combined.ClearPlaced(0x15D);
                Assert.That(combined.PlacedShowing, Is.EqualTo(1));
                Assert.That(combined.Showing, Is.EqualTo(1), "ClearPlaced must never touch death bursts");

                // Clear remaining placed group and step combined identically to baseline -> bit-for-bit identical output.
                combined.ClearPlaced(0x200);
                Assert.That(combined.PlacedShowing, Is.EqualTo(0));
                Assert.That(combined.Showing, Is.EqualTo(1));
                combined.Tick(null, tick);

                var combPos = new List<Vector3>(); var combA = new List<Vector4>(); var combB = new List<Vector4>(); var combC = new List<Vector2>(); var combIdx = new List<ushort>();
                combined.SnapshotMeshForTest(combPos, combA, combB, combC, combIdx);

                Assert.That(combPos.Count, Is.EqualTo(basePos.Count), "identical vertex count");
                Assert.That(combIdx.Count, Is.EqualTo(baseIdx.Count), "identical index count");
                for (int i = 0; i < basePos.Count; i++)
                {
                    Assert.That(combPos[i], Is.EqualTo(basePos[i]), $"pos[{i}]");
                    Assert.That(combA[i], Is.EqualTo(baseA[i]), $"a[{i}]");
                    Assert.That(combB[i], Is.EqualTo(baseB[i]), $"b[{i}]");
                    Assert.That(combC[i], Is.EqualTo(baseC[i]), $"c[{i}]");
                }
                for (int i = 0; i < baseIdx.Count; i++)
                    Assert.That(combIdx[i], Is.EqualTo(baseIdx[i]), $"idx[{i}]");
                Assert.That(combined.Started, Is.EqualTo(baseline.Started));
                Assert.That(combined.FromBody, Is.EqualTo(baseline.FromBody));
                Assert.That(combined.Showing, Is.EqualTo(baseline.Showing));
            }
            finally { baseline.Dispose(); combined.Dispose(); UnityEngine.Object.DestroyImmediate(go); }
        }

        [Test]
        public void PlacedFlyRejectsStaleHandlesAfterReleaseAndClearAndCullsNanSafely()
        {
            var go = new GameObject("PyreSmokeTests stale+nan camera");
            var smoke = new PyreSmoke(null);
            try
            {
                var camera = go.AddComponent<Camera>();
                camera.transform.SetPositionAndRotation(new Vector3(0, 0, -40), Quaternion.identity);
                var tick60 = new EffectContext(1f / 60f, 0, null, camera, true, null, Matrix4x4.identity);
                var tick30 = new EffectContext(1f / 30f, 0, null, camera, true, null, Matrix4x4.identity);

                static bool Finite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);
                static void AssertAllFinite(List<Vector3> pos, List<Vector4> a, List<Vector4> b, List<Vector2> c)
                {
                    for (int i = 0; i < pos.Count; i++)
                    {
                        Assert.That(Finite(pos[i].x) && Finite(pos[i].y) && Finite(pos[i].z), Is.True, $"pos[{i}] finite");
                        Assert.That(Finite(a[i].x) && Finite(a[i].y) && Finite(a[i].z) && Finite(a[i].w), Is.True, $"a[{i}] finite");
                        Assert.That(Finite(b[i].x) && Finite(b[i].y) && Finite(b[i].z) && Finite(b[i].w), Is.True, $"b[{i}] finite");
                        Assert.That(Finite(c[i].x) && Finite(c[i].y), Is.True, $"c[{i}] finite");
                    }
                }

                // 1. Stale generation rejection after ReleasePlaced finishes and the slot is re-allocated.
                var h1 = smoke.SpawnPlaced(new Vector3(0, 0, 0), 0.9f, 1.5f, 10u, history: 0.4f, group: 0x15D);
                Assert.That(h1.IsValid, Is.True);
                smoke.ReleasePlaced(h1);
                int guard = 0;
                while (smoke.PlacedShowing > 0 && guard++ < 120) smoke.Tick(null, tick30);
                Assert.That(smoke.PlacedShowing, Is.EqualTo(0));

                var h2 = smoke.SpawnPlaced(new Vector3(2, 1, 0), 0.85f, 1.5f, 20u, history: 0.4f, group: 0x15D);
                Assert.That(h2.IsValid, Is.True);
                Assert.That(h2.Index, Is.EqualTo(h1.Index), "released slot is reused");
                Assert.That(h2.Generation, Is.Not.EqualTo(h1.Generation), "reused slot advances generation");
                Assert.That(h2, Is.Not.EqualTo(h1));

                for (int i = 1; i <= 4; i++)
                    smoke.UpdatePlaced(h2, new Vector3(2f + i * 0.2f, 1f + i * 0.1f, 0f), 0.85f, 1.5f, 1f / 60f);
                smoke.FlushForTest(camera, gamma: true);

                var posA = new List<Vector3>(); var aA = new List<Vector4>(); var bA = new List<Vector4>(); var cA = new List<Vector2>(); var idxA = new List<ushort>();
                var posB = new List<Vector3>(); var aB = new List<Vector4>(); var bB = new List<Vector4>(); var cB = new List<Vector2>(); var idxB = new List<ushort>();
                smoke.SnapshotMeshForTest(posA, aA, bA, cA, idxA);
                Assert.That(posA.Count, Is.GreaterThan(4));

                // Stale h1 calls must be silently ignored and never alter or release h2.
                var staleSeed = new[] { new Vector3(90, 90, 0), new Vector3(85, 85, 0) };
                smoke.UpdatePlaced(h1, new Vector3(99, 99, 0), 0.05f, 6f, 1f / 60f);
                smoke.SeedPlacedTrail(h1, staleSeed, staleSeed.Length, 0.1f);
                smoke.ReleasePlaced(h1);
                smoke.FlushForTest(camera, gamma: true);
                smoke.SnapshotMeshForTest(posB, aB, bB, cB, idxB);
                Assert.That(posB, Is.EqualTo(posA), "stale handle after ReleasePlaced cannot mutate re-allocated slot");
                Assert.That(aB, Is.EqualTo(aA));
                Assert.That(bB, Is.EqualTo(bA));
                Assert.That(cB, Is.EqualTo(cA));
                Assert.That(idxB, Is.EqualTo(idxA));
                for (int i = 0; i < 60; i++) smoke.Tick(null, tick30);
                Assert.That(smoke.PlacedShowing, Is.EqualTo(1), "stale ReleasePlaced must not release h2");

                // 2. Stale generation rejection after ClearPlaced and re-allocation of the same slot.
                smoke.ClearPlaced(0x15D);
                Assert.That(smoke.PlacedShowing, Is.EqualTo(0));
                var h3 = smoke.SpawnPlaced(new Vector3(-3, 2, 0), 0.8f, 1.4f, 30u, history: 0.4f, group: 0x15D);
                Assert.That(h3.Index, Is.EqualTo(h2.Index), "cleared slot is reused");
                Assert.That(h3.Generation, Is.Not.EqualTo(h2.Generation), "cleared slot advances generation");

                for (int i = 1; i <= 4; i++)
                    smoke.UpdatePlaced(h3, new Vector3(-3f + i * 0.2f, 2f + i * 0.1f, 0f), 0.8f, 1.4f, 1f / 60f);
                smoke.FlushForTest(camera, gamma: true);
                smoke.SnapshotMeshForTest(posA, aA, bA, cA, idxA);

                smoke.UpdatePlaced(h2, new Vector3(-99, 99, 0), 0.05f, 5f, 1f / 60f);
                smoke.ReleasePlaced(h2);
                smoke.FlushForTest(camera, gamma: true);
                smoke.SnapshotMeshForTest(posB, aB, bB, cB, idxB);
                Assert.That(posB, Is.EqualTo(posA), "stale handle after ClearPlaced cannot mutate re-allocated slot");
                Assert.That(idxB, Is.EqualTo(idxA));
                for (int i = 0; i < 60; i++) smoke.Tick(null, tick30);
                Assert.That(smoke.PlacedShowing, Is.EqualTo(1), "stale ReleasePlaced after ClearPlaced must not release h3");

                // 3. NaN / Infinity positions passed to UpdatePlaced are safely culled and never corrupt the mesh.
                smoke.ClearPlaced();
                var hNan = smoke.SpawnPlaced(new Vector3(0, 0, 0), 0.9f, 1.5f, 77u, history: 0.5f, group: 0x15D);
                for (int i = 1; i <= 6; i++)
                    smoke.UpdatePlaced(hNan, new Vector3(i * 0.25f, i * 0.1f, 0f), 0.9f, 1.5f, 1f / 60f);
                smoke.FlushForTest(camera, gamma: true);
                Assert.That(smoke.Vertices, Is.GreaterThan(8));

                smoke.UpdatePlaced(hNan, new Vector3(float.NaN, 0f, 0f), 0.9f, 1.5f, 1f / 60f);
                smoke.FlushForTest(camera, gamma: true);
                Assert.That(smoke.Vertices, Is.EqualTo(0), "NaN placed fly emits zero vertices");
                Assert.That(smoke.Indices, Is.EqualTo(0));

                // A valid sibling fly still renders cleanly alongside a NaN / Infinity fly, with all finite vertices.
                var hGood = smoke.SpawnPlaced(new Vector3(4, 1, 0), 0.9f, 1.5f, 88u, history: 0.5f, group: 0x15D);
                for (int i = 1; i <= 5; i++)
                {
                    smoke.Tick(null, tick60);
                    smoke.UpdatePlaced(hGood, new Vector3(4f + i * 0.2f, 1f + i * 0.1f, 0f), 0.9f, 1.5f, 1f / 60f);
                }
                smoke.FlushForTest(camera, gamma: true);
                smoke.SnapshotMeshForTest(posA, aA, bA, cA, idxA);
                Assert.That(posA.Count, Is.GreaterThan(8), "sibling fly renders cleanly");
                AssertAllFinite(posA, aA, bA, cA);

                // Infinity along camera forward is culled safely too.
                smoke.UpdatePlaced(hNan, new Vector3(0f, 0f, float.PositiveInfinity), 0.9f, 1.5f, 1f / 60f);
                smoke.FlushForTest(camera, gamma: true);
                smoke.SnapshotMeshForTest(posB, aB, bB, cB, idxB);
                Assert.That(posB.Count, Is.EqualTo(posA.Count), "Infinity placed fly is culled without adding bad geometry");
                AssertAllFinite(posB, aB, bB, cB);

                // Recovering hNan to finite positions keeps every vertex finite.
                for (int i = 1; i <= 5; i++)
                {
                    smoke.Tick(null, tick60);
                    smoke.UpdatePlaced(hNan, new Vector3(-2f + i * 0.2f, i * 0.1f, 0f), 0.9f, 1.5f, 1f / 60f);
                }
                smoke.FlushForTest(camera, gamma: true);
                smoke.SnapshotMeshForTest(posB, aB, bB, cB, idxB);
                Assert.That(posB.Count, Is.GreaterThan(posA.Count), "recovered fly resumes rendering cleanly");
                AssertAllFinite(posB, aB, bB, cB);

                // 4. NaN / Infinity scalar parameters (light, scale, history) never leak non-finite vertices.
                var hBadParams = smoke.SpawnPlaced(new Vector3(1, 2, 0), float.NaN, float.PositiveInfinity, 123u, history: float.NaN, group: 0x15D);
                smoke.UpdatePlaced(hBadParams, new Vector3(1.2f, 2.1f, 0f), 0.8f, float.NaN, 1f / 60f);
                smoke.FlushForTest(camera, gamma: true);
                smoke.SnapshotMeshForTest(posB, aB, bB, cB, idxB);
                AssertAllFinite(posB, aB, bB, cB);
            }
            finally { smoke.Dispose(); UnityEngine.Object.DestroyImmediate(go); }
        }

        [Test]
        public void DeathBurstMeshMatchesIndependentPyreFlightMathAndCoexistsWithPlacedFlies()
        {
            var go = new GameObject("PyreSmokeTests independent camera");
            var smoke = new PyreSmoke(null);
            try
            {
                var camera = go.AddComponent<Camera>();
                camera.transform.SetPositionAndRotation(new Vector3(0, 5, -75), Quaternion.identity);
                Vector3 burstCentre = new Vector3(4, 2, 0);
                const float burstRadius = 9f;
                const uint burstSeed = 7777u;
                const float burstTime0 = 0.25f;
                const float dt = 1f / 60f;
                var tick = new EffectContext(dt, 0, null, camera, true, null, Matrix4x4.identity);

                // Independently compute expected primitives from PyreFlight for this exact burst.
                float tEval = burstTime0 + dt;
                int expectedVertices = tEval < PyreFlight.Flash ? 4 : 0;
                int expectedIndices = tEval < PyreFlight.Flash ? 6 : 0;
                int expectedLights = 0;
                var expectedHeadCentres = new List<Vector3>();
                var agesScratch = new float[PyreFlight.MaxSamples];
                for (int i = 0; i < PyreSmoke.Flies; i++)
                {
                    float u = PyreFlight.Rand(burstSeed, (uint)i, 90) * 2 - 1;
                    float phi = PyreFlight.Rand(burstSeed, (uint)i, 91) * 2 * Mathf.PI;
                    float s = Mathf.Sqrt(1 - u * u);
                    float r = burstRadius * 0.7f * Mathf.Pow(PyreFlight.Rand(burstSeed, (uint)i, 92), 0.33f);
                    var start = burstCentre + r * new Vector3(s * Mathf.Cos(phi), u * 0.8f, s * Mathf.Sin(phi));
                    var fly = PyreFlight.Make(burstCentre, burstRadius, start, burstSeed, i, PyreSmoke.Flies);
                    float age = tEval - fly.Delay;
                    if (age <= 0f) continue;
                    int n = PyreFlight.TrailAges(age, fly.Life, agesScratch);
                    if (n >= 2)
                    {
                        expectedVertices += 2 * n;
                        expectedIndices += 6 * (n - 1);
                    }
                    if (PyreFlight.Light(fly, age) > 0f)
                    {
                        expectedVertices += 4;
                        expectedIndices += 6;
                        expectedLights++;
                        expectedHeadCentres.Add(PyreFlight.Head(fly, burstCentre, burstRadius, age));
                    }
                }

                smoke.Play(burstCentre, burstRadius, burstSeed, 0, burstTime0);
                smoke.Tick(null, tick);
                var pos = new List<Vector3>(); var a = new List<Vector4>(); var b = new List<Vector4>(); var c = new List<Vector2>(); var idx = new List<ushort>();
                smoke.SnapshotMeshForTest(pos, a, b, c, idx);

                Assert.That(smoke.Vertices, Is.EqualTo(expectedVertices), "exact vertex count from independent PyreFlight math");
                Assert.That(smoke.Indices, Is.EqualTo(expectedIndices), "exact index count from independent PyreFlight math");
                Assert.That(smoke.MostLights, Is.EqualTo(expectedLights));
                // First quad is the flash (a.w == 2) centred at burstCentre.
                Assert.That(a[0].w, Is.EqualTo(2f));
                Vector3 flashCentre = (pos[0] + pos[1] + pos[2] + pos[3]) * 0.25f;
                Assert.That(Vector3.Distance(flashCentre, burstCentre), Is.LessThan(1e-3f));

                // Extract light quads (a.w == 1) and verify each matches its independent PyreFlight.Head position.
                var foundHeads = new List<Vector3>();
                for (int v = 0; v + 3 < pos.Count; v += 2)
                {
                    if (a[v].w == 1f)
                    {
                        foundHeads.Add((pos[v] + pos[v + 1] + pos[v + 2] + pos[v + 3]) * 0.25f);
                        v += 2;
                    }
                }
                Assert.That(foundHeads.Count, Is.EqualTo(expectedHeadCentres.Count));
                for (int i = 0; i < expectedHeadCentres.Count; i++)
                    Assert.That(Vector3.Distance(foundHeads[i], expectedHeadCentres[i]), Is.LessThan(1e-3f), $"light quad {i} matches PyreFlight.Head");

                // Coexistence: spawn placed flies alongside the active death burst and tick both for several frames.
                var h = smoke.SpawnPlaced(new Vector3(-15, 6, 0), 0.9f, 1.6f, 55u, group: 0x15D);
                for (int step = 1; step <= 8; step++)
                {
                    smoke.Tick(null, tick);
                    smoke.UpdatePlaced(h, new Vector3(-15f + step * 0.25f, 6f + step * 0.1f, 0f), 0.9f, 1.6f, dt);
                    smoke.FlushForTest(camera, gamma: true);
                }
                Assert.That(smoke.Showing, Is.EqualTo(1), "burst stays active alongside placed flies");
                Assert.That(smoke.PlacedShowing, Is.EqualTo(1));
                Assert.That(smoke.Started, Is.EqualTo(1), "placed flies do not alter Started");
                smoke.ClearPlaced(0x15D);
                Assert.That(smoke.PlacedShowing, Is.EqualTo(0));
                Assert.That(smoke.Showing, Is.EqualTo(1), "ClearPlaced preserves active burst");
            }
            finally { smoke.Dispose(); UnityEngine.Object.DestroyImmediate(go); }
        }

        [Test]
        public void PlacedPoolFullEvictsPredictablyAndMaxLoadFitsInMeshBuffers()
        {
            var go = new GameObject("PyreSmokeTests pool full camera");
            var smoke = new PyreSmoke(null);
            try
            {
                var camera = go.AddComponent<Camera>();
                camera.transform.SetPositionAndRotation(new Vector3(0, 5, -90), Quaternion.identity);
                var tick = new EffectContext(1f / 30f, 0, null, camera, true, null, Matrix4x4.identity);

                var handles = new PyreSmoke.PlacedFlyHandle[PyreSmoke.MaxPlaced];
                for (int i = 0; i < PyreSmoke.MaxPlaced; i++)
                {
                    int grp = i < 64 ? 1 : 2;
                    handles[i] = smoke.SpawnPlaced(new Vector3(-30f + (i % 16) * 4f, (i / 16) * 2f, 0f), 0.85f, 1.4f, (uint)(1000 + i), history: 0.7f, group: grp);
                    Assert.That(handles[i].IsValid, Is.True);
                }
                Assert.That(smoke.PlacedShowing, Is.EqualTo(PyreSmoke.MaxPlaced));

                // Age slot 5 (group 1) slightly more than others, and release slot 100 (group 2).
                smoke.UpdatePlaced(handles[5], new Vector3(-10f, 0f, 0f), 0.85f, 1.4f, 0.5f);
                smoke.ReleasePlaced(handles[100]);
                smoke.Tick(null, tick);

                // Spawning #129 must evict the releasing slot (100) first.
                var h129 = smoke.SpawnPlaced(new Vector3(0, 10, 0), 0.9f, 1.5f, 9991u, history: 0.7f, group: 1);
                Assert.That(smoke.PlacedShowing, Is.EqualTo(PyreSmoke.MaxPlaced));
                Assert.That(h129.Index, Is.EqualTo(handles[100].Index), "releasing slot evicted before active slots");
                Assert.That(h129.Generation, Is.Not.EqualTo(handles[100].Generation));

                // Spawning #130 for group 1 (no releasing slots left) must evict the oldest same-group slot (5).
                var h130 = smoke.SpawnPlaced(new Vector3(2, 10, 0), 0.9f, 1.5f, 9992u, history: 0.7f, group: 1);
                Assert.That(smoke.PlacedShowing, Is.EqualTo(PyreSmoke.MaxPlaced));
                Assert.That(h130.Index, Is.EqualTo(handles[5].Index), "oldest same-group slot evicted when no releasing slots remain");
                Assert.That(h130.Generation, Is.Not.EqualTo(handles[5].Generation));
                handles[100] = h129;
                handles[5] = h130;

                // Combined peak: big death bursts up to the shared fly budget, plus 128 active full-trail placed flies.
                for (int k = 0; k < PyreSmoke.Bursts; k++)
                    smoke.Play(new Vector3(k * 15f - 50f, -8f, 0f), 30f, (uint)(k * 7919 + 3), 0, 2.5f);
                for (int step = 1; step <= 30; step++)
                {
                    smoke.Tick(null, tick);
                    for (int i = 0; i < handles.Length; i++)
                        smoke.UpdatePlaced(handles[i], new Vector3(-30f + (i % 16) * 4f + step * 0.1f, (i / 16) * 2f + step * 0.05f, 0f), 0.85f, 1.4f, 1f / 30f);
                }
                smoke.FlushForTest(camera, gamma: true);

                Assert.That(smoke.Vertices, Is.GreaterThan(PyreSmoke.BurstMaxVertices / 2));
                Assert.That(smoke.Vertices, Is.LessThanOrEqualTo(PyreSmoke.MaxVertices));
                Assert.That(smoke.Indices, Is.LessThanOrEqualTo(PyreSmoke.MaxIndices));
                Assert.That(smoke.Vertices, Is.LessThanOrEqualTo(65535));
            }
            finally { smoke.Dispose(); UnityEngine.Object.DestroyImmediate(go); }
        }

        // lane B207 (small-leftovers): B79's rule for the burst-only path (no placed flies: a battle's deaths). A paused
        // frame keeps the last mesh, and every change a paused frame can still see rebuilds it once: the camera, its
        // shape (a resize), the gamma (F7 look switch), a new burst, the jobs/managed switch, and the game going on.
        [Test]
        public void BurstOnlyPausedFramesKeepTheMeshButRebuildWhenSomethingChanged()
        {
            var go = new GameObject("PyreSmokeTests burst pause");
            var smoke = new PyreSmoke(null);
            try
            {
                var camera = go.AddComponent<Camera>();
                camera.transform.SetPositionAndRotation(new Vector3(0, 0, -80), Quaternion.identity);
                var run = new EffectContext(1f / 60, 0, null, camera, true, null, Matrix4x4.identity);
                var paused = new EffectContext(0, 0, null, camera, true, null, Matrix4x4.identity);
                var pausedLinear = new EffectContext(0, 0, null, camera, false, null, Matrix4x4.identity);
                for (int k = 0; k < 3; k++) smoke.Play(new Vector3(k * 20 - 20, -10, 0), 9, (uint)(k * 7919 + 3), 0, 1.2f);
                smoke.Tick(null, run);
                Assert.That(smoke.Builds, Is.EqualTo(1), "a running frame builds");
                Assert.That(smoke.Indices, Is.GreaterThan(0));

                var pos0 = new List<Vector3>(); var a0 = new List<Vector4>(); var b0 = new List<Vector4>(); var c0 = new List<Vector2>(); var i0 = new List<ushort>();
                var pos1 = new List<Vector3>(); var a1 = new List<Vector4>(); var b1 = new List<Vector4>(); var c1 = new List<Vector2>(); var i1 = new List<ushort>();
                smoke.Tick(null, paused);
                long built = smoke.Builds;
                Assert.That(built, Is.EqualTo(1), "the first paused frame keeps the running frame's mesh (it was built after the ages moved)");
                smoke.SnapshotMeshForTest(pos0, a0, b0, c0, i0);
                for (int f = 0; f < 10; f++) smoke.Tick(null, paused);
                Assert.That(smoke.Builds, Is.EqualTo(built), "unchanged paused frames keep the mesh");
                Assert.That(smoke.PausedBuildsSkipped, Is.EqualTo(11));
                smoke.SnapshotMeshForTest(pos1, a1, b1, c1, i1);
                Assert.That(pos1, Is.EqualTo(pos0)); Assert.That(a1, Is.EqualTo(a0)); Assert.That(i1, Is.EqualTo(i0));
                FFXU.Tests.Allocations.None("a skipped paused frame", () => smoke.Tick(null, paused));

                // the camera turns while paused (the third-person camera): rebuilt once, then kept again
                camera.transform.rotation = Quaternion.Euler(0, 5, 0);
                smoke.Tick(null, paused);
                Assert.That(smoke.Builds, Is.EqualTo(++built), "a camera move while paused rebuilds");
                smoke.Tick(null, paused);
                Assert.That(smoke.Builds, Is.EqualTo(built), "and is kept after");

                // the window changes shape while paused (a resize): the projection and pixel size are new
                camera.rect = new Rect(0, 0, 0.5f, 1);
                smoke.Tick(null, paused);
                Assert.That(smoke.Builds, Is.EqualTo(++built), "a resize while paused rebuilds");
                smoke.Tick(null, paused);
                Assert.That(smoke.Builds, Is.EqualTo(built));

                // F7 while paused: the look's gamma flips
                smoke.Tick(null, pausedLinear);
                Assert.That(smoke.Builds, Is.EqualTo(++built), "a look switch while paused rebuilds");
                smoke.Tick(null, pausedLinear);
                Assert.That(smoke.Builds, Is.EqualTo(built));

                // the jobs/managed switch
                smoke.UseJobs = !smoke.UseJobs;
                smoke.Tick(null, pausedLinear);
                Assert.That(smoke.Builds, Is.EqualTo(++built), "a build-path switch while paused rebuilds");
                smoke.UseJobs = !smoke.UseJobs;
                smoke.Tick(null, pausedLinear);
                Assert.That(smoke.Builds, Is.EqualTo(++built));

                // a death while paused (a burst played from a held frame)
                smoke.Play(new Vector3(30, -10, 0), 9, 4242u, 0, 0.5f);
                smoke.Tick(null, pausedLinear);
                Assert.That(smoke.Builds, Is.EqualTo(++built), "a new burst while paused rebuilds");

                // the game goes on: every running frame builds again
                smoke.Tick(null, run);
                smoke.Tick(null, run);
                Assert.That(smoke.Builds, Is.EqualTo(built + 2), "running frames build");
            }
            finally { smoke.Dispose(); UnityEngine.Object.DestroyImmediate(go); }
        }

        // lane B207 review: custom projection changes (FFX squeeze/shift with unchanged m11/pixel size/aspect),
        // farClipPlane, UseJobs toggle on placed flies, and ClearPlaced leaving a burst active while paused must all
        // rebuild once and then resume skipping.
        [Test]
        public void PausedSkipRebuildsOnCustomProjectionFarClipUseJobsAndClearPlaced()
        {
            var go = new GameObject("PyreSmokeTests paused edge cases");
            var smoke = new PyreSmoke(null);
            var prevSandbox = PyreSmoke.SandboxCamera;
            try
            {
                var camera = go.AddComponent<Camera>();
                camera.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                camera.fieldOfView = 40f;
                camera.aspect = 16f / 9f;
                camera.nearClipPlane = 0.5f;
                camera.farClipPlane = 200f;
                PyreSmoke.SandboxCamera = camera;

                var run = new EffectContext(1f / 60f, 0, null, camera, true, null, Matrix4x4.identity);
                var paused = new EffectContext(0f, 0, null, camera, true, null, Matrix4x4.identity);

                // Start with a burst plus two placed flies: one centered, one off to the right just outside a narrow projection.
                smoke.Play(new Vector3(0, 0, 40), 9f, 123u, 0, 1.0f);
                var hIn = smoke.SpawnPlaced(new Vector3(0, 0, 30), 0.9f, 1.5f, 11u, history: 0.7f, group: 0x197);
                var hSide = smoke.SpawnPlaced(new Vector3(60, 0, 40), 0.9f, 1.5f, 22u, history: 0.7f, group: 0x197);
                var narrow = Matrix4x4.Perspective(40f, 16f / 9f, 0.5f, 200f);
                narrow.m00 *= 2.5f; // squeezed horizontal frustum so hSide at x=60,z=40 is outside
                camera.projectionMatrix = narrow;
                smoke.Tick(null, run);
                smoke.UpdatePlaced(hIn, new Vector3(0, 0, 30), 0.9f, 1.5f, 1f / 60f);
                smoke.UpdatePlaced(hSide, new Vector3(60, 0, 40), 0.9f, 1.5f, 1f / 60f);
                smoke.NotePlacedContext(camera, gamma: true);
                smoke.EnqueueForTest(camera);
                long built = smoke.Builds;
                Assert.That(built, Is.EqualTo(1));
                Assert.That(smoke.PlacedCulled, Is.EqualTo(1), "side fly starts culled under squeezed projection");

                // Unchanged paused frame skips.
                smoke.Tick(null, paused);
                smoke.NotePlacedContext(camera, gamma: true);
                smoke.EnqueueForTest(camera);
                Assert.That(smoke.Builds, Is.EqualTo(built));

                // Widening m00 only (same m11, pixelWidth, pixelHeight, aspect, nearClipPlane) must rebuild and un-cull hSide.
                var wide = narrow;
                wide.m00 *= 0.2f;
                camera.projectionMatrix = wide;
                smoke.Tick(null, paused);
                smoke.NotePlacedContext(camera, gamma: true);
                smoke.EnqueueForTest(camera);
                Assert.That(smoke.Builds, Is.EqualTo(++built), "custom projection m00 change while paused rebuilds");
                Assert.That(smoke.PlacedCulled, Is.EqualTo(0), "side fly enters view after projection widens");

                // Changing farClipPlane while paused rebuilds once, then skips again.
                camera.farClipPlane = 500f;
                smoke.Tick(null, paused);
                smoke.NotePlacedContext(camera, gamma: true);
                smoke.EnqueueForTest(camera);
                Assert.That(smoke.Builds, Is.EqualTo(++built), "farClipPlane change while paused rebuilds");
                smoke.Tick(null, paused);
                smoke.NotePlacedContext(camera, gamma: true);
                smoke.EnqueueForTest(camera);
                Assert.That(smoke.Builds, Is.EqualTo(built));

                // Toggling UseJobs while paused on the placed-flies path rebuilds once.
                smoke.UseJobs = !smoke.UseJobs;
                smoke.Tick(null, paused);
                smoke.NotePlacedContext(camera, gamma: true);
                smoke.EnqueueForTest(camera);
                Assert.That(smoke.Builds, Is.EqualTo(++built), "UseJobs toggle while paused rebuilds placed flies");
                smoke.UseJobs = !smoke.UseJobs;
                smoke.Tick(null, paused);
                smoke.NotePlacedContext(camera, gamma: true);
                smoke.EnqueueForTest(camera);
                Assert.That(smoke.Builds, Is.EqualTo(++built));

                // Clearing placed flies while paused leaves the burst active; next burst-only paused tick must rebuild without placed vertices.
                int vertsWithPlaced = smoke.Vertices;
                smoke.ClearPlaced(0x197);
                smoke.Tick(null, paused);
                Assert.That(smoke.Builds, Is.EqualTo(++built), "ClearPlaced with active burst rebuilds on paused burst-only tick");
                Assert.That(smoke.Vertices, Is.LessThan(vertsWithPlaced), "placed-fly vertices removed");
                Assert.That(smoke.Vertices, Is.GreaterThan(0), "burst vertices remain");

                // Subsequent unchanged burst-only paused tick skips with 0 B allocated.
                long skippedBefore = smoke.PausedBuildsSkipped;
                smoke.Tick(null, paused);
                Assert.That(smoke.Builds, Is.EqualTo(built));
                Assert.That(smoke.PausedBuildsSkipped, Is.EqualTo(skippedBefore + 1));
                FFXU.Tests.Allocations.None("burst-only paused skip after CameraChanged update", () => smoke.Tick(null, paused));
            }
            finally
            {
                PyreSmoke.SandboxCamera = prevSandbox;
                smoke.Dispose();
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void DeferredBuildRunsOncePerFrameIgnoresOtherCamerasAndSkipsUnchangedPause()
        {
            var mainGo = new GameObject("PyreSmokeTests main cam");
            var otherGo = new GameObject("PyreSmokeTests other cam");
            var smoke = new PyreSmoke(null);
            var prevSandbox = PyreSmoke.SandboxCamera;
            try
            {
                var mainCam = mainGo.AddComponent<Camera>();
                mainCam.transform.SetPositionAndRotation(new Vector3(0, 5, -50), Quaternion.identity);
                var otherCam = otherGo.AddComponent<Camera>();
                otherCam.transform.SetPositionAndRotation(new Vector3(20, 10, -50), Quaternion.identity);
                PyreSmoke.SandboxCamera = mainCam;

                var runCtx = new EffectContext(1f / 60f, 0, null, mainCam, true, null, Matrix4x4.identity);
                var pauseCtx = new EffectContext(0f, 0, null, mainCam, true, null, Matrix4x4.identity);

                var h = smoke.SpawnPlaced(new Vector3(0, 5, 0), 0.9f, 1.5f, 77u, history: 0.7f, group: 0x15D);
                for (int i = 1; i <= 5; i++)
                {
                    smoke.Tick(null, runCtx);
                    smoke.UpdatePlaced(h, new Vector3(i * 0.2f, 5f + i * 0.1f, 0f), 0.9f, 1.5f, 1f / 60f);
                    smoke.NotePlacedContext(mainCam, gamma: true);
                }
                Assert.That(smoke.Builds, Is.EqualTo(0), "deferred path does not build inside Tick while placed flies live");

                // A secondary/capture camera must not trigger Build or clear the dirty flag.
                smoke.EnqueueForTest(otherCam);
                Assert.That(smoke.Builds, Is.EqualTo(0), "non-Classic/Sandbox camera must never build");

                // Main camera triggers exactly one Build even if Enqueue fires twice in one frame.
                smoke.EnqueueForTest(mainCam);
                Assert.That(smoke.Builds, Is.EqualTo(1));
                Assert.That(smoke.Indices, Is.GreaterThan(6));
                smoke.EnqueueForTest(mainCam);
                Assert.That(smoke.Builds, Is.EqualTo(1), "second Enqueue in same frame must not rebuild");

                // Paused (dt == 0) with unchanged fly & stationary camera: Build is skipped while frozen mesh remains ready.
                Vector3 pausedPos = new Vector3(5 * 0.2f, 5f + 5 * 0.1f, 0f);
                int pausedIndices = smoke.Indices;
                for (int i = 0; i < 6; i++)
                {
                    smoke.Tick(null, pauseCtx);
                    smoke.UpdatePlaced(h, pausedPos, 0.9f, 1.5f, 0f);
                    smoke.NotePlacedContext(mainCam, gamma: true);
                    smoke.EnqueueForTest(mainCam);
                }
                Assert.That(smoke.Builds, Is.EqualTo(1), "unchanged paused frames skip redundant CPU mesh rebuilds");
                Assert.That(smoke.Indices, Is.EqualTo(pausedIndices), "frozen mesh stays populated for drawing");

                // Camera moves while still paused -> billboards must rebuild once, then skip again.
                mainCam.transform.position = new Vector3(2, 5, -50);
                smoke.Tick(null, pauseCtx);
                smoke.UpdatePlaced(h, pausedPos, 0.9f, 1.5f, 0f);
                smoke.NotePlacedContext(mainCam, gamma: true);
                smoke.EnqueueForTest(mainCam);
                Assert.That(smoke.Builds, Is.EqualTo(2), "camera move while paused triggers billboard rebuild");
                smoke.Tick(null, pauseCtx);
                smoke.UpdatePlaced(h, pausedPos, 0.9f, 1.5f, 0f);
                smoke.NotePlacedContext(mainCam, gamma: true);
                smoke.EnqueueForTest(mainCam);
                Assert.That(smoke.Builds, Is.EqualTo(2), "once rebuilt for new paused camera pose, subsequent paused frames skip again");

                // ClearPlaced leaves zero stale indices and never rebuilds an empty mesh.
                smoke.ClearPlaced(0x15D);
                smoke.EnqueueForTest(mainCam);
                Assert.That(smoke.Indices, Is.EqualTo(0));
                Assert.That(smoke.Builds, Is.EqualTo(2));
            }
            finally
            {
                PyreSmoke.SandboxCamera = prevSandbox;
                smoke.Dispose();
                UnityEngine.Object.DestroyImmediate(mainGo);
                UnityEngine.Object.DestroyImmediate(otherGo);
            }
        }

        private static byte[] Words(params uint[] words)
        {
            var bytes = new byte[words.Length * 4];
            for (int i = 0; i < words.Length; i++) System.BitConverter.GetBytes(words[i]).CopyTo(bytes, i * 4);
            return bytes;
        }
        private static uint Bits(float f) => (uint)System.BitConverter.SingleToInt32Bits(f);
        [Test]
        public void AHeldBossDeathLeavesFromTheBodyKeptWhileItWasDrawn()
        {
            // lane B581 (owner 2026-12-20 sins06): a boss's own end is held until the game stops drawing the body; the
            // body sampled while it was drawn sets the count, not the fallback dozen (Jecht's aeon released about ten)
            var smoke = new PyreSmoke(null);
            var ctx = new EffectContext(0, 0, null, null, true, null, Matrix4x4.identity);
            try
            {
                Assert.That(smoke.KeepBody(10, 5), Is.EqualTo(0), "no world, nothing to keep");
                smoke.KeepBodyForTest(10, PyreSmoke.Points, new Vector3(0, 20, 0), 40f);
                Assert.That(smoke.KeepBody(10, 2), Is.EqualTo(PyreSmoke.Points), "within KeepEvery: the kept sample");
                Assert.That(smoke.KeepBody(10, 100), Is.EqualTo(PyreSmoke.Points), "a sample with no points keeps the last good one");
                smoke.OnEvent(Death(0x14, serial: 9), ctx);
                Assert.That(smoke.FromKeptBody, Is.EqualTo(1));
                Assert.That(smoke.LastBodyRadius, Is.EqualTo(40f));
                Assert.That(smoke.LastFlyCount, Is.EqualTo(PyreSmoke.CountForRadius(40f)));
                Assert.That(smoke.LastFlyCount, Is.GreaterThanOrEqualTo(100), "a big body's swarm");
                // the kept body went with its death: the next death in the slot has nothing kept
                smoke.OnEvent(Death(0x14, serial: 10), ctx);
                Assert.That(smoke.FromKeptBody, Is.EqualTo(1));
                Assert.That(smoke.LastFlyCount, Is.EqualTo(PyreSmoke.Flies));
                // a room change, F7 or quit let every kept body go
                smoke.KeepBodyForTest(10, 50, Vector3.zero, 30f);
                smoke.Kill();
                smoke.OnEvent(Death(0x14, serial: 11), ctx);
                Assert.That(smoke.FromKeptBody, Is.EqualTo(1));
            }
            finally { smoke.Dispose(); }
        }

        [Test]
        public void PyreCensusEntriesParse()
        {
            var e = PyreCensusSelfTest.ParseEntries("12:81,0,0; 5:82,0,8;bad;0:1,2,3;7:1,2;9:x,0,0");
            Assert.That(e, Is.EqualTo(new List<(int, int, int, int)> { (12, 81, 0, 0), (5, 82, 0, 8) }));
            Assert.That(PyreCensusSelfTest.ParseEntries("110:1,0,1+110:81,0,0;110:82,0,8"),
                Is.EqualTo(new List<(int, int, int, int)> { (110, 1, 0, 1), (110, 81, 0, 0), (110, 82, 0, 8) }), "'+' splits too");
            Assert.That(PyreCensusSelfTest.CountBefore(60f), Is.EqualTo(64), "before B581: capped at 64");
            Assert.That(PyreSmoke.CountForRadius(60f), Is.EqualTo(PyreSmoke.MaxFlies));
        }

        private static FxEvent Death(uint actor, uint serial = 45, uint kind = 3, uint part = 0x2a)
        {
            var list = new List<FxEvent>();
            Assert.That(FxEvent.Decode(Words(2, 609, 10, 0x1044, actor, kind, 0x10414, part, Bits(10), Bits(0), Bits(-40), serial), list), Is.True);
            return list[0];
        }

        [Test]
        public void PlacedFliesOutsideTheViewAreNotBuiltButTheirTrailsIntoItAre()
        {
            // lane B197: a field room's flies are mostly off the screen; only those that can show are built
            var go = new GameObject("PyreSmokeTests cull camera");
            var all = new PyreSmoke(null);
            var shown = new PyreSmoke(null);
            try
            {
                var camera = go.AddComponent<Camera>();
                camera.fieldOfView = 40f;
                camera.aspect = 16f / 9f;
                camera.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                // in view; its head off the screen to the left with its trail reaching back in; behind; far aside
                var paths = new System.Func<float, Vector3>[]
                {
                    t => new Vector3(t, 0, 30),
                    t => new Vector3(Mathf.Lerp(0f, -80f, t), 0, 60),
                    t => new Vector3(t, 0, -40),
                    t => new Vector3(400 + t, 0, 30),
                };
                var inAll = new PyreSmoke.PlacedFlyHandle[paths.Length];
                var inShown = new PyreSmoke.PlacedFlyHandle[2];
                for (int i = 0; i < paths.Length; i++)
                {
                    inAll[i] = all.SpawnPlaced(paths[i](0f), 0.9f, 1.5f, (uint)(11 + i), history: 0.7f, group: 0x197);
                    if (i < 2) inShown[i] = shown.SpawnPlaced(paths[i](0f), 0.9f, 1.5f, (uint)(11 + i), history: 0.7f, group: 0x197);
                }
                for (int step = 1; step <= 30; step++)
                {
                    float t = step / 30f;
                    for (int i = 0; i < paths.Length; i++)
                    {
                        all.UpdatePlaced(inAll[i], paths[i](t), 0.9f, 1.5f, 1f / 60f);
                        if (i < 2) shown.UpdatePlaced(inShown[i], paths[i](t), 0.9f, 1.5f, 1f / 60f);
                    }
                }
                all.FlushForTest(camera, gamma: true);
                shown.FlushForTest(camera, gamma: true);
                Assert.That(all.PlacedShowing, Is.EqualTo(4));
                Assert.That(all.PlacedCulled, Is.EqualTo(2), "behind and far aside are left out; the one whose trail reaches in is kept");
                Assert.That(shown.PlacedCulled, Is.EqualTo(0));
                Assert.That(shown.Vertices, Is.GreaterThan(8), "both that can show are built, trail and light");
                Assert.That(all.Vertices, Is.EqualTo(shown.Vertices), "the culled flies added nothing that could be seen");
                Assert.That(all.Indices, Is.EqualTo(shown.Indices));

                // turned round, the one behind is in front: nothing the camera faces is culled
                camera.transform.rotation = Quaternion.Euler(0, 180, 0);
                all.FlushForTest(camera, gamma: true);
                Assert.That(all.PlacedCulled, Is.EqualTo(3), "only the one now in front (at z -40) is built");
            }
            finally
            {
                all.Dispose();
                shown.Dispose();
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void SubMeshesPartitionSmokeLightAndFlashCleanlyForBothJobsAndManaged()
        {
            if (!PyreSmoke.Available) Assert.Ignore("PyreSmoke's shader does not run here");
            var go = new GameObject("PyreSmokeTests submesh camera");
            var smoke = new PyreSmoke(null);
            try
            {
                var camera = go.AddComponent<Camera>();
                camera.transform.SetPositionAndRotation(new Vector3(0, 5, -75), Quaternion.identity);
                smoke.Play(new Vector3(0, 2, 0), 30f, 555u, 0, 0.25f);
                var h = smoke.SpawnPlaced(new Vector3(4, 3, 0), 0.9f, 1.5f, 77u, history: 0.7f, group: 0x197);
                for (int step = 1; step <= 6; step++)
                    smoke.UpdatePlaced(h, new Vector3(4f + step * 0.2f, 3f + step * 0.1f, 0f), 0.9f, 1.5f, 1f / 60f);

                int[] jobsCounts = null;
                List<ushort> jobsIdx = null;
                foreach (bool useJobs in new[] { true, false })
                {
                    smoke.UseJobs = useJobs;
                    smoke.FlushForTest(camera, gamma: true);
                    Assert.That(smoke.SmokeIndices, Is.GreaterThan(0), "smoke ribbon submesh populated");
                    Assert.That(smoke.LightIndices, Is.GreaterThan(0), "light quad submesh populated");
                    Assert.That(smoke.FlashIndices, Is.EqualTo(6), "active flash submesh populated");
                    Assert.That(smoke.SmokeIndices + smoke.LightIndices + smoke.FlashIndices, Is.EqualTo(smoke.Indices));

                    var pos = new List<Vector3>(); var a = new List<Vector4>(); var b = new List<Vector4>();
                    var c = new List<Vector2>(); var idx = new List<ushort>();
                    smoke.SnapshotMeshForTest(pos, a, b, c, idx);
                    int sEnd = smoke.SmokeIndices;
                    int lEnd = sEnd + smoke.LightIndices;
                    for (int i = 0; i < sEnd; i++) Assert.That(a[idx[i]].w, Is.EqualTo(0f), $"submesh 0 idx[{i}] is smoke");
                    // lane B249: a burst's light quads carry kind 1; the placed fly's own quad carries 1.25, the kind that
                    // switches its glow's low-pass on. The fly is known by its seed, wherever the builder puts its quad.
                    float placedSeed = PyreFlight.Rand(77u, 0, 9);
                    var placedQuad = new HashSet<int>(); int burstIndices = 0;
                    for (int i = sEnd; i < lEnd; i++)
                    {
                        bool placed = b[idx[i]].y == placedSeed;
                        if (placed) placedQuad.Add(idx[i]); else burstIndices++;
                        // review (B249): the literal kinds, not PlacedKind (a test against the rule's own value can't fail)
                        Assert.That(a[idx[i]].w, Is.EqualTo(placed && PyreSmoke.FarFlyFade ? 1.25f : 1f),
                            $"submesh 1 idx[{i}]: {(placed ? "the placed fly's" : "a burst's")} light quad");
                    }
                    Assert.That(placedQuad.Count, Is.EqualTo(4), "the placed fly drew one light quad (known by its seed): the one with kind 1.25");
                    Assert.That(burstIndices, Is.GreaterThan(0), "the burst drew light quads, all kind 1");
                    for (int i = lEnd; i < idx.Count; i++) Assert.That(a[idx[i]].w, Is.EqualTo(2f), $"submesh 2 idx[{i}] is flash");

                    if (useJobs) { jobsCounts = new[] { smoke.SmokeIndices, smoke.LightIndices, smoke.FlashIndices }; jobsIdx = idx; }
                    else
                    {
                        Assert.That(new[] { smoke.SmokeIndices, smoke.LightIndices, smoke.FlashIndices }, Is.EqualTo(jobsCounts), "managed matches jobs submesh counts");
                        Assert.That(idx, Is.EqualTo(jobsIdx), "managed matches jobs partitioned indices");
                    }
                }
            }
            finally { smoke.Dispose(); UnityEngine.Object.DestroyImmediate(go); }
        }

        // Review of B210: the ribbon trim moved the smoke's strands (narrower quads change how made/share interpolate
        // inside each trapezoid: 704 pixels past 16/255 in a 64-fly death) and saved nothing measurable once the shader's
        // gates were back (test-box 0.803 vs 0.756 ms), so ribbons are full width again: every ribbon vertex sits at its
        // half-width (across = +-1), on both build paths.
        [Test]
        public void RibbonsAreBuiltFullWidthOnBothPaths()
        {
            if (!PyreSmoke.Available) Assert.Ignore("PyreSmoke's shader does not run here");
            var go = new GameObject("PyreSmokeTests ribbon width camera");
            var smoke = new PyreSmoke(null);
            try
            {
                var camera = go.AddComponent<Camera>();
                camera.transform.SetPositionAndRotation(new Vector3(0, 5, -75), Quaternion.identity);
                smoke.Play(new Vector3(0, 2, 0), 30f, 555u, 0, 0.25f);
                var h = smoke.SpawnPlaced(new Vector3(4, 3, 0), 0.9f, 1.5f, 77u, history: 0.7f, group: 0x197);
                for (int step = 1; step <= 6; step++)
                    smoke.UpdatePlaced(h, new Vector3(4f + step * 0.2f, 3f + step * 0.1f, 0f), 0.9f, 1.5f, 1f / 60f);
                for (int frame = 0; frame < 90; frame++)
                    smoke.Tick(null, new EffectContext(1f / 60f, 0, null, camera, true, null, Matrix4x4.identity));

                foreach (bool useJobs in new[] { true, false })
                {
                    smoke.UseJobs = useJobs;
                    smoke.FlushForTest(camera, gamma: true);
                    var pos = new List<Vector3>(); var a = new List<Vector4>(); var b = new List<Vector4>();
                    var c = new List<Vector2>(); var idx = new List<ushort>();
                    smoke.SnapshotMeshForTest(pos, a, b, c, idx);
                    int ribbon = 0;
                    var seen = new HashSet<ushort>();
                    for (int i = 0; i < smoke.SmokeIndices; i++)
                    {
                        if (!seen.Add(idx[i])) continue;
                        var va = a[idx[i]]; var vb = b[idx[i]];
                        Assert.That(va.w, Is.EqualTo(0f), "submesh 0 is smoke");
                        Assert.That(Mathf.Abs(va.x), Is.EqualTo(vb.w).Within(1e-6f * Mathf.Max(1f, vb.w)),
                            $"{(useJobs ? "jobs" : "managed")}: ribbon vertex {idx[i]} at across {va.x / vb.w}, not the edge");
                        ribbon++;
                    }
                    Assert.That(ribbon, Is.GreaterThan(20), $"{(useJobs ? "jobs" : "managed")}: ribbons were built");
                }
            }
            finally { smoke.Dispose(); UnityEngine.Object.DestroyImmediate(go); }
        }

        // Review of B210: a light quad keeps its full width (the level streak) and loses height only where FragLight
        // draws nothing visible.
        [Test]
        public void LightQuadTrimKeepsTheStreakAndCutsOnlyDarkHeight()
        {
            Assert.That(PyreSmokeMath.LightQuadYScale(1f, 20f), Is.EqualTo(1f), "a small light keeps its whole quad");
            Assert.That(PyreSmokeMath.LightQuadYScale(0f, 80f), Is.EqualTo(1f), "smoke is not a light");
            Assert.That(PyreSmokeMath.LightQuadYScale(2f, 80f), Is.EqualTo(1f), "the flash is not a light");
            float ys = PyreSmokeMath.LightQuadYScale(1f, 80f);
            Assert.That(ys * 80f, Is.EqualTo(PyreSmokeMath.LightQuadReach).Within(1e-4f));
            // the brightest term past the cut (no streak: px.y is the cut, so it is at most exp(-2.94 * 36^2) there)
            float r = PyreSmokeMath.LightQuadReach / 1.1f;   // the breath can shrink r by 1/1.1
            float worst = Mathf.Exp(-r * r / 2.25f) * 3.2f + Mathf.Exp(-r * r / 20.25f) * 1.6f + Mathf.Exp(-r / 6f) * 0.18f
                + Mathf.Exp(-r * r / 144f) * 0.32f;
            Assert.That(worst * 1.1f * 255f, Is.LessThan(0.5f), "every radial term is under 0.5/255 past the cut");
        }

        // Review of B210: the baked noise holds the integer hash's exact 16-bit values (the shader blends them in float,
        // as ffxu-dev's ValNoise did), so the noise is the same function wherever the indices don't wrap.
        [Test]
        public void BakedNoiseIsTheShadersIntegerHash()
        {
            // the hash FfxuPyreSmoke.shader used in ffxu-dev (Hash, Val, Val2), written out here on its own
            static uint Hash(uint x, uint y, uint z)
            {
                uint h = x * 1597334677u ^ y * 3812015801u ^ z * 2798796415u;
                h = (h ^ (h >> 15)) * 0x2c1b3c6du;
                h ^= h >> 12; h *= 0x297a2d39u; h ^= h >> 15;
                return h;
            }
            for (int x = -20; x < 108; x += 7)
            for (int y = -6; y < 10; y++)
            for (int z = 0; z < 128; z += 13)
                Assert.That(PyreSmoke.NoiseHash(x, y, z), Is.EqualTo(Hash((uint)x, (uint)y, (uint)z)), $"({x},{y},{z})");
        }

        // Review of B210: the palette the LUT is baked from is ffxu-dev's Pal(t), the same maths.
        [Test]
        public void BakedPaletteIsTheShadersPal()
        {
            static float S(float x) => Mathf.Clamp01(x) * Mathf.Clamp01(x) * (3f - 2f * Mathf.Clamp01(x));
            for (float t = -2f; t <= 66f; t += 0.37f)
            {
                float s = 0.5f + 0.5f * Mathf.Sin(6.2832f * t), u = 0.5f + 0.5f * Mathf.Sin(6.2832f * (t * 0.63f + 0.2f));
                Vector3 a = new(0f, 0.85f, 1f), b = new(0.3f, 0.35f, 1f), c = new(0.95f, 0.3f, 1f), d = new(0.15f, 1f, 0.7f);
                Vector3 cool = Vector3.Lerp(Vector3.Lerp(a, b, s), Vector3.Lerp(c, d, s), u);
                float g = S((0.5f + 0.5f * Mathf.Sin(6.2832f * (t * 0.41f + 0.55f)) - 0.82f) / 0.15f);
                Vector3 warm = Vector3.Lerp(new Vector3(1f, 0.2f, 0.55f), new Vector3(1f, 0.62f, 0.12f), 0.5f + 0.5f * Mathf.Sin(6.2832f * t * 1.3f));
                Vector3 want = Vector3.Lerp(cool, warm, g), got = PyreSmoke.EvalPalette(t);
                Assert.That((want - got).magnitude, Is.LessThan(1e-5f), $"t {t}");
            }
        }
    }
}
