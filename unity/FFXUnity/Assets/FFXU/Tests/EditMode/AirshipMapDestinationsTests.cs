// FFXU (lane B463a, airship-world-map): the game's 26 airship destination ids (NavMapDestinations) must agree with
// the 9-place discoverable catalog (AirshipMapData) the step-2 screen already uses, so a place the board shows as
// found is the row the game's list holds. Facts only (ids, maps, bits); no game text.
using System.Collections.Generic;
using FFXU.Runtime.AirshipMap;
using NUnit.Framework;

namespace FFXU.Tests
{
    public sealed class AirshipMapDestinationsTests
    {
        [Test]
        public void TheListTakesIdsOneToTwentySixButTwelve()
        {
            Assert.That(NavMapDestinations.Count, Is.EqualTo(26));
            int listed = 0;
            for (int id = -1; id <= 28; id++)
                if (NavMapDestinations.IsListId(id)) listed++;
            Assert.That(listed, Is.EqualTo(25));
            Assert.That(NavMapDestinations.IsListId(12), Is.False, "id 12 is not in the game's list");
            Assert.That(NavMapDestinations.IsListId(0), Is.False);
            Assert.That(NavMapDestinations.IsListId(27), Is.False);
        }

        [Test]
        public void EveryListIdHasARegion()
        {
            for (int id = 1; id <= NavMapDestinations.Count; id++)
            {
                if (!NavMapDestinations.IsListId(id)) continue;
                Assert.That(NavMapDestinations.RegionOf(id), Is.Not.EqualTo(NavMapRegion.None), "id " + id);
            }
        }

        [Test]
        public void EachDiscoverableBitBelongsToExactlyOneId()
        {
            var idOfBit = new Dictionary<int, int>();
            for (int id = 1; id <= NavMapDestinations.Count; id++)
            {
                int bit = NavMapDestinations.BitOf(id);
                if (bit < 0) continue;
                Assert.That(idOfBit.ContainsKey(bit), Is.False, $"bit {bit} claimed by ids {(idOfBit.TryGetValue(bit, out int o) ? o : 0)} and {id}");
                idOfBit[bit] = id;
            }
            var catalogBits = new List<int>();
            foreach (var d in AirshipMapData.Destinations) catalogBits.Add(d.Bit);
            Assert.That(idOfBit.Keys, Is.EquivalentTo(catalogBits), "the 9 catalog bits, one id each");
        }

        [Test]
        public void ADiscoverableIdLandsOnItsCatalogMap()
        {
            for (int id = 1; id <= NavMapDestinations.Count; id++)
            {
                int bit = NavMapDestinations.BitOf(id);
                if (bit < 0) continue;
                Assert.That(NavMapDestinations.Map(id), Is.EqualTo(AirshipMapData.MapForBit(bit)), "id " + id);
            }
        }

        [Test]
        public void StoryRowsCarryNoBit()
        {
            // Besaid (2), Luca (4), Bevelle (16), Zanarkand (15): story rows, always shown once reached
            foreach (int id in new[] { 2, 4, 15, 16 })
                Assert.That(NavMapDestinations.BitOf(id), Is.EqualTo(-1), "id " + id);
        }

        [Test]
        public void TheTwoPasswordRowsShareAMapButNotABit()
        {
            Assert.That(NavMapDestinations.Map(19), Is.EqualTo(NavMapDestinations.Map(20)));
            Assert.That(NavMapDestinations.BitOf(19), Is.Not.EqualTo(NavMapDestinations.BitOf(20)));
            Assert.That(new[] { NavMapDestinations.BitOf(19), NavMapDestinations.BitOf(20) }, Is.EquivalentTo(new[] { 4, 6 }));
        }
    }
}
