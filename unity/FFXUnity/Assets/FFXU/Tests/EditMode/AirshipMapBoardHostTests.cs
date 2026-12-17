// FFXU (lane B463a, airship-world-map): the board host's facts (METHOD.md step 3). On the NavMap room the list is
// "shown" exactly when one of the game's list layers (10..12) is on, the question is layer 29, and without a NavMap
// reader (B400 not landed) every read is inactive, so the board never takes over the game's own list.
using FFXU.Api;
using FFXU.Runtime.AirshipMap;
using NUnit.Framework;

namespace FFXU.Tests
{
    public sealed class AirshipMapBoardHostTests
    {
        private static Snapshot Room(int map, params int[] shownLayers)
        {
            var s = new Snapshot();
            s.World.Map = (ushort)map;
            s.Layers.Valid = true;
            s.Layers.Scene = 3;
            for (short id = 1; id <= 40; id++)
            {
                bool shown = System.Array.IndexOf(shownLayers, (int)id) >= 0;
                s.Layers.Entries.Add(new LayerEntry { Scene = 3, Id = id, Shown = shown });
            }
            s.Layers.Entries.Add(new LayerEntry { Scene = 4, Id = 11, Shown = true }); // another scene's layer 11
            return s;
        }

        private static NavMapRead Live() => new NavMapRead(true, 2, 5, 21);

        [Test]
        public void TheListIsShownByAnyOfLayersTenToTwelve()
        {
            foreach (int layer in new[] { 10, 11, 12 })
            {
                var f = AirshipMapBoardHost.FactsOf(Room(AirshipMapData.NavMapRoom, 1, layer), Live);
                Assert.That(f.OnNavMap && f.ListShown, Is.True, "layer " + layer);
                Assert.That(f.AskShown, Is.False);
            }
            var main = AirshipMapBoardHost.FactsOf(Room(AirshipMapData.NavMapRoom, 1, 9, 13), Live);
            Assert.That(main.ListShown, Is.False, "the main buttons: neighbours of the list layers are not the list");
        }

        [Test]
        public void AnotherScenesLayerIsNotTheList()
        {
            var f = AirshipMapBoardHost.FactsOf(Room(AirshipMapData.NavMapRoom, 1), Live);
            Assert.That(f.ListShown, Is.False, "layer 11 of scene 4 does not count while scene 3 is up");
        }

        [Test]
        public void TheGamesQuestionIsLayerTwentyNine()
        {
            var f = AirshipMapBoardHost.FactsOf(Room(AirshipMapData.NavMapRoom, 11, 29), Live);
            Assert.That(f.AskShown, Is.True);
        }

        [Test]
        public void OffTheNavMapNothingIsOn()
        {
            var f = AirshipMapBoardHost.FactsOf(Room(194, 10, 11, 29), Live);
            Assert.That(f.OnNavMap || f.ListShown || f.AskShown || f.Read.Active, Is.False, "the bridge (194) is not the NavMap");
            var loading = Room(AirshipMapData.NavMapRoom, 11);
            loading.World.MapChange = true;
            Assert.That(AirshipMapBoardHost.FactsOf(loading, Live).OnNavMap, Is.False, "a map change in progress");
            Assert.That(AirshipMapBoardHost.FactsOf(null, Live).OnNavMap, Is.False);
        }

        [Test]
        public void WithoutAReaderTheBoardNeverTakesTheList()
        {
            var flow = new NavMapBoardFlow();
            var s = Room(AirshipMapData.NavMapRoom, 11);
            for (int f = 0; f < 120; f++)
            {
                var a = flow.Tick(AirshipMapBoardHost.FactsOf(s, null), f / 60.0);
                Assert.That(a.ShowBoard || a.HoldInput || a.TapScan != 0, Is.False, "frame " + f);
            }
            Assert.That(flow.Phase, Is.EqualTo(BoardPhase.Off));
        }

        [Test]
        public void TheProbeReadsTheArrowCardNotTheFirstActor()
        {
            var s = Room(AirshipMapData.NavMapRoom, 11);
            s.Actors.Add(new Actor { Model = "c000", Position = new UnityEngine.Vector3(1f, 2f, 3f) });
            s.Actors.Add(new Actor { Model = AirshipMapArrowProbe.ArrowModel, Position = new UnityEngine.Vector3(40f, -5f, 7f) });
            Assert.That(AirshipMapArrowProbe.ArrowAt(s, out var at), Is.True);
            Assert.That(at, Is.EqualTo(new UnityEngine.Vector3(40f, -5f, 7f)));
            Assert.That(AirshipMapArrowProbe.ArrowAt(Room(AirshipMapData.NavMapRoom), out _), Is.False, "no arrow card");
        }

        [Test]
        public void EveryDiscoverablePlaceCarriesItsListId()
        {
            var places = AirshipMapData.BuildPlaces(0x07f5, null);
            foreach (var p in places)
            {
                Assert.That(NavMapDestinations.IsListId(p.DestId), Is.True, p.Id);
                Assert.That(NavMapDestinations.BitOf(p.DestId), Is.EqualTo(p.Bit), p.Id);
                Assert.That(NavMapDestinations.Map(p.DestId), Is.EqualTo(p.Map), p.Id);
            }
        }
    }
}
