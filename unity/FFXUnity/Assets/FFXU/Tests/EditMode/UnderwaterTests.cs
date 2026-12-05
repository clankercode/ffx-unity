using FFXU.Runtime;
using FFXU.Runtime.Effects;
using FFXU.Runtime.Looks.Underwater;
using FFXU.Runtime.UI.Battle;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests.EditMode
{
    /// <summary>Lane R8: the underwater look's switch, what counts as the game's overlay, and the swim ripple's tint.</summary>
    public sealed class UnderwaterTests
    {
        [TestCase("off", UnderwaterLook.Off)]
        [TestCase("classic", UnderwaterLook.Off)]
        [TestCase("false", UnderwaterLook.Off)]
        [TestCase("on", UnderwaterLook.On)]
        [TestCase("true", UnderwaterLook.On)]
        public void TheFlagParses(string arg, UnderwaterLook expected) => Assert.AreEqual(expected, UnderwaterRuntime.Parse(arg));

        [TestCase(null)]
        [TestCase("")]
        [TestCase("maybe")]
        public void AnUnknownFlagLeavesTheSetting(string arg) => Assert.IsNull(UnderwaterRuntime.Parse(arg));

        [Test]
        public void TheLookIsOnByDefault() => Assert.AreEqual(UnderwaterLook.On, new UserSettings().Underwater);

        [Test]
        public void TheSettingSurvivesASave()
        {
            var settings = new UserSettings { Underwater = UnderwaterLook.Off };
            var back = JsonUtility.FromJson<UserSettings>(JsonUtility.ToJson(settings));
            Assert.AreEqual(UnderwaterLook.Off, back.Underwater);
        }

        [TestCase("cdsp00_a-fp0", true)]
        [TestCase("cdsp00_a-fp1", true)]
        [TestCase("bjyt02-fp22", true)]
        [TestCase("bjyt02-fp23", false)] // Baaj's other effects (bubbles, light) stay the game's
        [TestCase("cdsp00_a-fp2", false)]
        [TestCase("magic-0176", false)]  // the Sahagin's own effect
        [TestCase(null, false)]
        public void OnlyTheListedOverlaysAreLeftOut(string id, bool overlay) => Assert.AreEqual(overlay, UnderwaterSense.IsOverlay(id));

        [Test]
        public void TheSwimRippleIsAWhiteGridWithNoAlpha()
        {
            Assert.IsTrue(UnderwaterSense.IsSwimTint(new Color(1, 1, 1, 0)));
            Assert.IsFalse(UnderwaterSense.IsSwimTint(new Color(1, 1, 1, .5f)), "a grid that fades is a transition, not the swim");
            Assert.IsFalse(UnderwaterSense.IsSwimTint(new Color(1, .6f, .3f, 0)), "a warm tint (heat haze) is not water");
        }

        [Test]
        public void AHiddenGridIsNotTheSwim()
        {
            var frame = new EffectDrawView.Frame { DistortionVertices = 81 };
            for (int i = 0; i < 81; i++) frame.DistortionColours[i] = new Color(1, 1, 1, 0);
            Assert.IsTrue(UnderwaterSense.IsSwimGrid(true, frame));
            Assert.IsFalse(UnderwaterSense.IsSwimGrid(false, frame));
            frame.DistortionVertices = 0;
            Assert.IsFalse(UnderwaterSense.IsSwimGrid(true, frame));
        }

        [Test]
        public void TheAbsorptionTakesRedFirstAndBlueLast()
        {
            var p = UnderwaterParams.Default;
            Assert.Greater(p.Absorb.x, p.Absorb.y);
            Assert.Greater(p.Absorb.y, p.Absorb.z);
            Assert.GreaterOrEqual(p.FogStart, 60f, "the first 6 m stay clear so near fighters keep their warmth");
            Assert.That(p.LightDirection.y, Is.LessThan(-.5f), "the light comes down from the surface");
        }

        private static byte[] Header(byte water, ushort header = 68)
        {
            var b = new byte[header];
            b[0] = (byte)'F'; b[1] = (byte)'X'; b[2] = (byte)'B'; b[3] = (byte)'V';
            b[4] = 3; b[6] = (byte)header; b[50] = water;
            return b;
        }

        [Test]
        public void TheWaterByteNeedsItsMark()
        {
            Assert.AreEqual(-1, BattleView.WaterOf(Header(0), 68), "0: a library from before byte 50");
            Assert.AreEqual(0, BattleView.WaterOf(Header(0x80), 68));
            Assert.AreEqual(BattleView.WaterBattle | BattleView.WaterMap, BattleView.WaterOf(Header(0x89), 68));
            Assert.AreEqual(-1, BattleView.WaterOf(Header(0x81), 40), "too short");
            var b = Header(0x81); b[0] = 0;
            Assert.AreEqual(-1, BattleView.WaterOf(b, 68), "not a view");
        }

        [Test]
        public void TheGamesFlagsDecide()
        {
            Assert.AreEqual("battle", UnderwaterSense.FromFlags(BattleView.WaterBattle, battle: true));
            Assert.AreEqual("", UnderwaterSense.FromFlags(BattleView.WaterField, battle: true), "a fight on land after a swim");
            Assert.AreEqual("field", UnderwaterSense.FromFlags(BattleView.WaterField | BattleView.WaterEvent, battle: false));
            Assert.AreEqual("", UnderwaterSense.FromFlags(BattleView.WaterBattle, battle: false), "a stale battle flag");
            Assert.AreEqual("", UnderwaterSense.FromFlags(BattleView.WaterMap, battle: false), "the map's byte alone (the camera may be above the water)");
            Assert.AreEqual("", UnderwaterSense.FromFlags(0, battle: false));
            Assert.AreEqual("", UnderwaterSense.FromFlags(-1, battle: false), "no flags: the fallback decides");
        }

        [Test]
        public void TheListCoversWhatTheFlagsMissAndTheGridNeverDoesWithFlags()
        {
            Assert.AreEqual("field", UnderwaterSense.Decide(BattleView.WaterField, false, overlayShown: true, swimGrid: true));
            Assert.AreEqual("overlay", UnderwaterSense.Decide(0, false, overlayShown: true, swimGrid: false), "Baaj: flags dry, overlay drawn");
            Assert.AreEqual("", UnderwaterSense.Decide(0, false, overlayShown: false, swimGrid: true), "a hot room's haze with the flags there");
            Assert.AreEqual("swim", UnderwaterSense.Decide(-1, false, overlayShown: false, swimGrid: true), "an older library");
            Assert.AreEqual("battle", UnderwaterSense.Decide(BattleView.WaterBattle, true, overlayShown: false, swimGrid: false));
        }
    }
}
