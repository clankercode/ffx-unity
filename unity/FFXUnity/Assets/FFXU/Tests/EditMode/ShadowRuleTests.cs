// FFXU (lane R7, shadows): the light rule and the setting's parsing.
using FFXU.Runtime.Looks;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests.EditMode
{
    public class ShadowRuleTests
    {
        [Test]
        public void TravelIsAgainstTheShaderVectorAndKeepsItsBearing()
        {
            // the shader lights n by dot(L, n): L towards the light; light from the +x side, 60° up, travels to -x, down
            var toward = ShadowRule.FromAngles(60, 270) * -1; // travel to -x means towards light is +x and up
            var travel = ShadowRule.Travel(toward);
            Assert.That(travel.y, Is.LessThan(0), "travels downwards");
            Assert.That(travel.x, Is.LessThan(0), "away from the light's side");
            Assert.That(ShadowRule.Elevation(travel), Is.EqualTo(60).Within(.01f));
        }

        [Test]
        public void ElevationIsClampedToASunLikeHeight()
        {
            Assert.That(ShadowRule.Elevation(ShadowRule.Travel(-ShadowRule.FromAngles(5, 100))), Is.EqualTo(ShadowRule.MinElevation).Within(.01f));
            Assert.That(ShadowRule.Elevation(ShadowRule.Travel(-ShadowRule.FromAngles(89, 100))), Is.EqualTo(ShadowRule.MaxElevation).Within(.01f));
            // a light from below still casts downwards
            Assert.That(ShadowRule.Elevation(ShadowRule.Travel(-ShadowRule.FromAngles(-30, 100))), Is.EqualTo(ShadowRule.MinElevation).Within(.01f));
        }

        [Test]
        public void BearingSurvivesTheClamp()
        {
            var raw = -ShadowRule.FromAngles(10, 123);
            var t = ShadowRule.Travel(raw);
            Assert.That(Mathf.Atan2(t.x, t.z) * Mathf.Rad2Deg, Is.EqualTo(123).Within(.05f));
        }

        [Test]
        public void NoKeyLightGivesTheDefaultSun()
        {
            var t = ShadowRule.Travel(Vector3.zero);
            Assert.That(ShadowRule.Elevation(t), Is.EqualTo(ShadowRule.DefaultElevation).Within(.01f));
            Assert.That(ShadowRule.Travel(new Vector3(float.NaN, 1, 0)), Is.EqualTo(t));
        }

        [Test]
        public void StrengthFollowsTheKeyAgainstTheAmbient()
        {
            var ambient = new Vector3(.4f, .4f, .4f);
            Assert.That(ShadowRule.Strength(Vector3.zero, ambient), Is.EqualTo(0));
            Assert.That(ShadowRule.Strength(new Vector3(.1f, .1f, .1f), ambient), Is.EqualTo(0).Within(1e-4f), "a weak key: none");
            Assert.That(ShadowRule.Strength(new Vector3(.9f, .9f, .9f), ambient), Is.EqualTo(ShadowRule.MaxStrength).Within(1e-3f), "a sunny room");
            float mid = ShadowRule.Strength(new Vector3(.4f, .4f, .4f), ambient);
            Assert.That(mid, Is.GreaterThan(0).And.LessThan(ShadowRule.MaxStrength));
        }

        [Test]
        public void TheTableOverridesStrengthAndDirection()
        {
            ShadowRule.Table["test99"] = new ShadowRule.Entry(elevation: 50, strength: .2f);
            try
            {
                var l = ShadowRule.For("/map/test/test99/", -ShadowRule.FromAngles(70, 10), Vector3.one, Vector3.zero);
                Assert.That(l.Strength, Is.EqualTo(.2f).Within(1e-5f));
                Assert.That(ShadowRule.Elevation(l.Travel), Is.EqualTo(50).Within(.01f));
                Assert.That(Mathf.Atan2(l.Travel.x, l.Travel.z) * Mathf.Rad2Deg, Is.EqualTo(10).Within(.05f), "the game's bearing kept");
            }
            finally { ShadowRule.Table.Remove("test99"); }
        }

        [Test]
        public void LevelKeyIsTheShortName()
        {
            Assert.AreEqual("bsil00", ShadowRule.Key("/map/bsil/bsil00/"));
            Assert.AreEqual("", ShadowRule.Key(""));
        }

        [Test]
        public void ParseAndClassic()
        {
            Assert.AreEqual(ShadowLevel.Off, ShadowRule.Parse("OFF", ShadowLevel.High));
            Assert.AreEqual(ShadowLevel.Low, ShadowRule.Parse("low", ShadowLevel.High));
            Assert.AreEqual(ShadowLevel.High, ShadowRule.Parse("high", ShadowLevel.Off));
            Assert.AreEqual(ShadowLevel.Low, ShadowRule.Parse("nonsense", ShadowLevel.Low));
            Assert.AreEqual(ShadowLevel.Low, ShadowRule.Parse(null, ShadowLevel.Low));
            Assert.AreEqual(ShadowLevel.Off, ShadowSettings.Effective(2, classic: true));
            Assert.AreEqual(ShadowLevel.High, ShadowSettings.Effective(2, classic: false));
        }
    }
}
