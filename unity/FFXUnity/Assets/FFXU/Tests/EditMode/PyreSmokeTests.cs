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

        [Test]
        public void TheSameBurstIsTheSameEveryTime()
        {
            var a = Fly(5); var b = Fly(5);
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

        private static byte[] Words(params uint[] words)
        {
            var bytes = new byte[words.Length * 4];
            for (int i = 0; i < words.Length; i++) System.BitConverter.GetBytes(words[i]).CopyTo(bytes, i * 4);
            return bytes;
        }
        private static uint Bits(float f) => (uint)System.BitConverter.SingleToInt32Bits(f);
        private static FxEvent Death(uint actor, uint serial = 45)
        {
            var list = new List<FxEvent>();
            Assert.That(FxEvent.Decode(Words(2, 609, 10, 0x1044, actor, 3, 0x10414, 0x2a, Bits(10), Bits(0), Bits(-40), serial), list), Is.True);
            return list[0];
        }
    }
}
