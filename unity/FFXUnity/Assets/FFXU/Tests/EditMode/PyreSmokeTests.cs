// FFXU (lane R1b, pyreflies): the Smoke pyreflies' flight, their hook into a fiend's death and their setting.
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
            // the same game time reached in 30, 60 and 144 frames a second: the same points
            var ages = new[] { new float[PyreFlight.MaxSamples], new float[PyreFlight.MaxSamples], new float[PyreFlight.MaxSamples] };
            int[] fps = { 30, 60, 144 };
            var counts = new int[3];
            for (int k = 0; k < 3; k++)
            {
                double age = 0;
                for (int i = 0; i < fps[k] * 2; i++) age += 1.0 / fps[k];
                counts[k] = PyreFlight.TrailAges((float)age, 4f, ages[k]);
            }
            Assert.That(counts[1], Is.EqualTo(counts[0]));
            Assert.That(counts[2], Is.EqualTo(counts[0]));
            for (int i = 0; i < counts[0]; i++)
            {
                Assert.That(ages[1][i], Is.EqualTo(ages[0][i]).Within(1e-4f), $"point {i} at 60 fps");
                Assert.That(ages[2][i], Is.EqualTo(ages[0][i]).Within(1e-4f), $"point {i} at 144 fps");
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
        public void EightDeathsAtOnceFitTheMesh()
        {
            int vertices = 0, indices = 0;
            // each burst: a flash and each fly's light and longest trail
            vertices += PyreSmoke.Bursts * (4 + PyreSmoke.Flies * (4 + 2 * PyreFlight.MaxSamples));
            indices += PyreSmoke.Bursts * (6 + PyreSmoke.Flies * (6 + 6 * (PyreFlight.MaxSamples - 1)));
            Assert.That(PyreSmoke.MaxVertices, Is.GreaterThanOrEqualTo(vertices));
            Assert.That(PyreSmoke.MaxIndices, Is.GreaterThanOrEqualTo(indices));
            Assert.That(PyreSmoke.MaxVertices, Is.LessThanOrEqualTo(65535), "16-bit indices");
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
