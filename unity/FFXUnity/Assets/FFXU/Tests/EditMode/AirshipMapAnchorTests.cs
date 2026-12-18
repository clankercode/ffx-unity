// FFXU (lane B463b, airship-map-design): where the game's list-route arrow stands for each destination
// (NavMapDestinations.ArrowAnchor, from hiku2100's worker 9) and the places built on it (AirshipMapData.PlaceAnchor,
// PlaceUv, BuildPlaces). Every list id has a point and only those have; each Search place's point lies by its Search
// trigger; all 9 discoverable places get one, the two password rows that share a landing map at the same point.
#nullable enable
using FFXU.Runtime.AirshipMap;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests
{
    public sealed class AirshipMapAnchorTests
    {
        [Test]
        public void EveryListIdHasAnArrowAnchorAndOnlyThoseDo()
        {
            int with = 0;
            for (int id = -1; id <= NavMapDestinations.Count + 1; id++)
            {
                bool has = NavMapDestinations.ArrowAnchor(id, out Vector2 xz);
                Assert.That(has, Is.EqualTo(NavMapDestinations.IsListId(id)), "id " + id);
                if (!has)
                {
                    Assert.That(xz, Is.EqualTo(Vector2.zero), "id " + id + ": nothing to read");
                    continue;
                }
                with++;
                // the board square in field units: x 0..80, z -80..0 (AirshipMapMath.BoardFrame)
                Assert.That(xz.x >= 0f && xz.x <= AirshipMapMath.BoardSize, Is.True, "id " + id + " x " + xz.x);
                Assert.That(xz.y >= -AirshipMapMath.BoardSize && xz.y <= 0f, Is.True, "id " + id + " z " + xz.y);
            }
            Assert.That(with, Is.EqualTo(NavMapDestinations.Count - 1), "ids 1..26 but 12");
            Assert.That(NavMapDestinations.ArrowAnchor(12, out _), Is.False, "12 is not in the list");
            Assert.That(NavMapDestinations.ArrowAnchor(0, out _), Is.False);
            Assert.That(NavMapDestinations.ArrowAnchor(27, out _), Is.False);
        }

        [Test]
        public void EverySearchPlacesArrowStandsByItsSearchTrigger()
        {
            // Pins the table to B355's facts: a Search box's centre (x = SearchX, z = -SearchY; the display shows |x| and
            // |z|) and the list arrow's point for that place's row lie within 1.5 board units.
            int search = 0;
            foreach (var d in AirshipMapData.Destinations)
            {
                if (d.IsPassword) continue;
                search++;
                int id = NavMapDestinations.IdOfBit(d.Bit);
                Assert.That(id, Is.GreaterThan(0), d.Id);
                Assert.That(NavMapDestinations.ArrowAnchor(id, out Vector2 xz), Is.True, d.Id + " (id " + id + ")");
                float distance = Vector2.Distance(xz, new Vector2(d.SearchX, -d.SearchY));
                Assert.That(distance, Is.LessThanOrEqualTo(1.5f), d.Id + " (id " + id + "): " + distance);
            }
            Assert.That(search, Is.EqualTo(6));
        }

        [Test]
        public void EveryDiscoverablePlaceGetsAnAnchorAndThePasswordPairSharesOne()
        {
            var all = AirshipMapData.Destinations;
            Assert.That(all.Length, Is.EqualTo(9));
            foreach (var d in all)
            {
                int id = NavMapDestinations.IdOfBit(d.Bit);
                Assert.That(AirshipMapData.PlaceAnchor(d.Bit, out Vector2 uv), Is.True, d.Id);
                Assert.That(uv.x, Is.InRange(0f, 1f), d.Id);
                Assert.That(uv.y, Is.InRange(0f, 1f), d.Id);
                Assert.That(NavMapDestinations.ArrowAnchor(id, out Vector2 xz), Is.True, d.Id);
                Assert.That(uv, Is.EqualTo(AirshipMapMath.FieldToUv(xz.x, xz.y)), d.Id + ": the arrow's point in board uv");
            }
            Assert.That(AirshipMapData.PlaceAnchor(all[7].Bit, out Vector2 first), Is.True, all[7].Id);
            Assert.That(AirshipMapData.PlaceAnchor(all[8].Bit, out Vector2 second), Is.True, all[8].Id);
            Assert.That(all[7].Id, Is.EqualTo("password_2"));
            Assert.That(all[8].Id, Is.EqualTo("password_3"));
            Assert.That(first, Is.EqualTo(second), "ids 19 and 20: the same point");
            Assert.That(AirshipMapData.PlaceAnchor(-1, out _), Is.False, "no bit");
            Assert.That(AirshipMapData.PlaceAnchor(1, out _), Is.False, "a bit no destination has");
        }

        [Test]
        public void BuildPlacesStandsEachPlaceOnItsArrowAnchor()
        {
            var places = AirshipMapData.BuildPlaces(0x07f5, null);
            Assert.That(places.Length, Is.EqualTo(AirshipMapData.Destinations.Length));
            for (int i = 0; i < places.Length; i++)
            {
                var d = AirshipMapData.Destinations[i];
                Assert.That(AirshipMapData.PlaceAnchor(d.Bit, out Vector2 uv), Is.True, d.Id);
                Assert.That(places[i].Uv, Is.EqualTo(uv), d.Id);
                Assert.That(places[i].DestId, Is.EqualTo(NavMapDestinations.IdOfBit(d.Bit)), d.Id);
            }
            // search_3 (Besaid Falls, bit 7, row id 22): the arrow at field (30.580002, -74.61525), in board uv
            var falls = places[2];
            Assert.That(falls.Id, Is.EqualTo("search_3"));
            Assert.That(falls.Uv.x, Is.EqualTo(30.580002f / 80f).Within(1e-4f));
            Assert.That(falls.Uv.y, Is.EqualTo((80f - 74.61525f) / 80f).Within(1e-4f));
            Assert.That(Vector2.Distance(falls.Uv, AirshipMapMath.SearchToUv(31, 75)), Is.GreaterThan(0f),
                "no longer the Search trigger's centre");
        }

        [Test]
        public void OnlyABitWithoutAnArrowFallsBackToTheTriggerOrAStandIn()
        {
            // facts outside the catalog, on bits no list row carries: Search falls back to the trigger's centre, a
            // password row to the stand-in spread
            var stray = AirshipDestinationFact.Search("stray", 1, 14, 60, 14);
            Assert.That(AirshipMapData.PlaceAnchor(stray.Bit, out _), Is.False);
            Assert.That(AirshipMapData.PlaceUv(stray), Is.EqualTo(AirshipMapMath.SearchToUv(14, 60)));
            var locked = AirshipDestinationFact.Password("locked", 3, 2, 9, "11.31", " #1");
            Assert.That(AirshipMapData.PlaceAnchor(locked.Bit, out _), Is.False);
            Assert.That(AirshipMapData.PlaceUv(locked), Is.EqualTo(new Vector2(0.55f + 0.12f * 2, 0.45f + 0.13f * 2)));
            // a catalog fact takes the arrow of its row, as BuildPlaces does
            Assert.That(AirshipMapData.PlaceAnchor(AirshipMapData.Destinations[2].Bit, out Vector2 arrow), Is.True);
            Assert.That(AirshipMapData.PlaceUv(AirshipMapData.Destinations[2]), Is.EqualTo(arrow));
        }
    }
}
