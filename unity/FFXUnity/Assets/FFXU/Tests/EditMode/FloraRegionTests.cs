using FFXU.Runtime.Looks.Flora;
using NUnit.Framework;

namespace FFXU.Tests.EditMode
{
    /// <summary>Lane B404: a room's flora set comes from its region, never from a list of rooms.</summary>
    public sealed class FloraRegionTests
    {
        [TestCase("mcfr00")]
        [TestCase("mcfr03")]
        [TestCase("mcfr04")]
        [TestCase("mcfr12")]
        [TestCase("mcfr13")]
        [TestCase("maca02")]
        [TestCase("maca04")]
        [TestCase("mcyt00")]
        [TestCase("/map/mcfr/mcfr00/")]
        [TestCase("/map/maca/maca02/")]
        public void MacalaniaRoomsTakeTheMacalaniaSet(string room) =>
            Assert.AreEqual(FloraSet.Macalania, FloraRegions.SetFor(room));

        [TestCase("klyt00")]
        [TestCase("klyt01")]
        [TestCase("ptkl02")]
        [TestCase("/map/klyt/klyt00/")]
        public void KilikaKeepsTheDefaultSet(string room) =>
            Assert.AreEqual(FloraSet.Default, FloraRegions.SetFor(room));

        [TestCase("genk00")]
        [TestCase("genk01")]
        [TestCase("genk15")]
        [TestCase("genk16")]
        [TestCase("/map/genk/genk01/")]
        public void MoonflowRoomsTakeTheMoonflowSet(string room) =>
            Assert.AreEqual(FloraSet.Moonflow, FloraRegions.SetFor(room));

        [TestCase(FloraSet.Macalania, true)]
        [TestCase(FloraSet.Moonflow, false)]
        [TestCase(FloraSet.Default, false)]
        public void OnlyMacalaniaReadsTheHeroTable(FloraSet set, bool reads) =>
            Assert.AreEqual(reads, FloraHeroes.SetHasHeroes(set));

        [TestCase("bjyt02")]
        [TestCase("bsil02")]
        [TestCase("kami00")]
        [TestCase("")]
        [TestCase(null)]
        public void OtherRegionsKeepTheDefaultSet(string room) =>
            Assert.AreEqual(FloraSet.Default, FloraRegions.SetFor(room));

        [Test]
        public void TheSetCanBeForcedBackToDefaultForBeforePictures()
        {
            Assert.AreEqual(FloraSet.Default, FloraRegions.SetFor("mcfr00", "default"));
            Assert.AreEqual(FloraSet.Macalania, FloraRegions.SetFor("mcfr00", "auto"));
            Assert.AreEqual(FloraSet.Macalania, FloraRegions.SetFor("mcfr00", null));
            Assert.AreEqual(FloraSet.Default, FloraRegions.SetFor("klyt00", "auto"));
            Assert.AreEqual(FloraSet.Default, FloraRegions.SetFor("genk01", "default"));
            Assert.AreEqual(FloraSet.Moonflow, FloraRegions.SetFor("genk01", "auto"));
        }

        // lane B578: only Macalania's set reads the scene classifier; the Moonflow's rooms skip that worker pass
        [TestCase(FloraSet.Macalania, true)]
        [TestCase(FloraSet.Moonflow, false)]
        [TestCase(FloraSet.Default, false)]
        public void OnlyMacalaniaClassifiesTheScene(FloraSet set, bool classifies) =>
            Assert.AreEqual(classifies, FloraRegions.ClassifiesScene(set));
    }
}
