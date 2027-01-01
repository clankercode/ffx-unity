// FFXU (lane B64, room-graph): EditMode tests for region mapping, cache round-trip, edge merging, layout, and view.
using System;
using System.Collections.Generic;
using System.IO;
using FFXU.Runtime.DebugTools;
using FFXU.Runtime.UI.Text;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    public sealed class RoomGraphTests
    {
        private GameObject _host;
        private string _tempDir;

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "ffxu-room-graph-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
        }

        [TearDown]
        public void TearDown()
        {
            // outside play mode Unity never tells the view it is destroyed, so its 3D scene is ended here
            if (_host != null && _host.TryGetComponent(out RoomGraphView made)) made.Scene3DForTest.Dispose();
            if (_host != null) UnityEngine.Object.DestroyImmediate(_host);
            if (!string.IsNullOrEmpty(_tempDir) && Directory.Exists(_tempDir))
            {
                try { Directory.Delete(_tempDir, true); }
                catch (Exception) { }
            }
        }

        // ---- 1. Region table tests --------------------------------------------------------------------------------------

        [Test]
        public void RegionTableMapsAllCatalogueAreaPrefixesAndFallsBackToOther()
        {
            // Every field area prefix present in the FFX map catalogue must resolve to its region (or explicit Other).
            var expected = new Dictionary<string, string>
            {
                { "bsil", "Besaid" }, { "bsvr", "Besaid" }, { "bsyt", "Besaid" },
                { "slik", "S.S. Liki" },
                { "ptkl", "Kilika" }, { "klyt", "Kilika" }, { "kilk", "Kilika" },
                { "swin", "S.S. Winno" },
                { "lchb", "Luca" }, { "luca", "Luca" }, { "bltz", "Luca" },
                { "mihn", "Mi'ihen" },
                { "kino", "Mushroom Rock" },
                { "djyt", "Djose" },
                { "genk", "Moonflow" },
                { "guad", "Guadosalam" }, { "ikai", "Guadosalam" },
                { "kami", "Thunder Plains" },
                { "mcfr", "Macalania" }, { "maca", "Macalania" }, { "mcyt", "Macalania" },
                { "bika", "Bikanel" }, { "azit", "Bikanel" },
                { "bvyt", "Bevelle" }, { "stbv", "Bevelle" },
                { "nagi", "Calm Lands" }, { "lmyt", "Calm Lands" },
                { "mtgz", "Gagazet" },
                { "zkrn", "Zanarkand" }, { "dome", "Zanarkand" },
                { "hiku", "Airship" }, { "ssbt", "Airship" },
                { "sins", "Sin" },
                { "bjyt", "Baaj" }, { "cdsp", "Baaj" },
                { "znkd", "Zanarkand (dream)" },
                { "omeg", "Omega" },
                { "grid", "Other" }, { "mmmc", "Other" }, { "titl", "Other" }, { "test", "Other" },
            };

            foreach (var kv in expected)
            {
                var info = RoomGraphRegions.ForLevelOrCode(kv.Key);
                Assert.That(info.Name, Is.EqualTo(kv.Value), $"prefix '{kv.Key}'");
                var fromPath = RoomGraphRegions.ForLevelOrCode($"/map/{kv.Key}/{kv.Key}00/");
                Assert.That(fromPath.Id, Is.EqualTo(info.Id), $"level path for '{kv.Key}'");
            }

            Assert.That(RoomGraphRegions.ForLevelOrCode("zzzz").Id, Is.EqualTo(RoomGraphRegions.OtherId));
            Assert.That(RoomGraphRegions.ForLevelOrCode("").Id, Is.EqualTo(RoomGraphRegions.OtherId));
            Assert.That(RoomGraphRegions.ForLevelOrCode(null).Id, Is.EqualTo(RoomGraphRegions.OtherId));
        }

        [Test]
        public void WorldMapAnchorsPlaceRegionsInExpectedRelativeGeography()
        {
            var besaid = RoomGraphRegions.ByRegionId("besaid");
            var kilika = RoomGraphRegions.ByRegionId("kilika");
            var luca = RoomGraphRegions.ByRegionId("luca");
            var zanarkand = RoomGraphRegions.ByRegionId("zanarkand");
            var gagazet = RoomGraphRegions.ByRegionId("gagazet");
            var calm = RoomGraphRegions.ByRegionId("calm-lands");

            // Y increases downward (North is smaller Y, South is larger Y; West is smaller X, East is larger X).
            Assert.That(besaid.Anchor.x, Is.LessThan(kilika.Anchor.x), "Besaid is west of Kilika");
            Assert.That(besaid.Anchor.y, Is.GreaterThan(kilika.Anchor.y), "Besaid is lower (south) than Kilika");
            Assert.That(luca.Anchor.y, Is.LessThan(kilika.Anchor.y), "Luca is north of Kilika");
            Assert.That(zanarkand.Anchor.y, Is.LessThan(gagazet.Anchor.y), "Zanarkand is north of Gagazet");
            Assert.That(gagazet.Anchor.y, Is.LessThan(calm.Anchor.y), "Gagazet is north of Calm Lands");
        }

        // ---- 2. Edge merging & parsing tests ----------------------------------------------------------------------------

        [Test]
        public void TwoWayExitsMergeIntoOneEdgeAndOneWayAndSelfLoopsAreHandled()
        {
            var rooms = new[]
            {
                new RoomNode(10, "bsil0000", "/map/bsil/bsil00/", "bsil", "Besaid - Beach", "besaid"),
                new RoomNode(11, "bsil0200", "/map/bsil/bsil02/", "bsil", "Besaid - Valley", "besaid"),
                new RoomNode(12, "bsil0300", "/map/bsil/bsil03/", "bsil", "Besaid - Promontory", "besaid"),
                new RoomNode(20, "slik0000", "/map/slik/slik00/", "slik", "S.S. Liki - Deck", "ss-liki"),
            };
            var exits = new Dictionary<int, IReadOnlyList<int>>
            {
                // 10 <-> 11 (two-way), 10 -> 10 (self-loop ignored), 10 -> 999 (external), duplicate 11 ignored
                { 10, new[] { 11, 11, 10, 999 } },
                // 11 <-> 10 (two-way), 11 -> 12 (one-way)
                { 11, new[] { 10, 12 } },
                // 12 -> 20 (one-way cross-region)
                { 12, new[] { 20 } },
                { 20, Array.Empty<int>() },
            };

            var model = RoomGraphData.BuildModel("k", "us", rooms, exits);

            Assert.That(model.Rooms.Count, Is.EqualTo(4));
            Assert.That(model.Edges.Count, Is.EqualTo(3), "reciprocal 10<->11 merges to 1 edge, plus 11->12 and 12->20");

            var twoWay = FindEdge(model.Edges, 10, 11);
            Assert.That(twoWay.HasValue, Is.True);
            Assert.That(twoWay.Value.TwoWay, Is.True);
            Assert.That(twoWay.Value.CrossRegion, Is.False);

            var oneWayIntra = FindEdge(model.Edges, 11, 12);
            Assert.That(oneWayIntra.HasValue, Is.True);
            Assert.That(oneWayIntra.Value.TwoWay, Is.False);
            Assert.That(oneWayIntra.Value.CrossRegion, Is.False);

            var oneWayCross = FindEdge(model.Edges, 12, 20);
            Assert.That(oneWayCross.HasValue, Is.True);
            Assert.That(oneWayCross.Value.TwoWay, Is.False);
            Assert.That(oneWayCross.Value.CrossRegion, Is.True);

            Assert.That(model.RoomsByMap[10].ExternalExits, Is.EqualTo(new[] { 999 }));
            Assert.That(model.RoomsByMap[10].Exits, Is.EqualTo(new[] { 11 }));
            Assert.That(model.RoomsByMap[20].Incoming, Is.EqualTo(new[] { 12 }));
        }

        [Test]
        public void ParsesCatalogueAndExitsJsonIgnoringBattleStages()
        {
            string catalogue = @"{
                ""languages"": [""us""],
                ""levels"": [
                    {
                        ""kind"": ""field"",
                        ""level"": ""/map/bsil/bsil00/"",
                        ""code"": ""bsil"",
                        ""place"": { ""us"": ""Besaid - Beach"" },
                        ""events"": [
                            { ""name"": ""bsil0000"", ""map"": 70, ""place"": { ""us"": ""Besaid - Beach"" } },
                            { ""name"": ""bsil0001"", ""map"": 71, ""place"": {} }
                        ]
                    },
                    {
                        ""kind"": ""battle"",
                        ""level"": ""/btlmap/bsil/bsil00_a/"",
                        ""code"": ""bsil"",
                        ""events"": []
                    }
                ]
            }";
            string exits = @"{ ""maps"": { ""70"": [71], ""71"": [70] } }";

            var model = RoomGraphData.ParseCatalogueAndExits(catalogue, exits, "us", "test-key");
            Assert.That(model.Rooms.Count, Is.EqualTo(2));
            Assert.That(model.RoomsByMap[70].Place, Is.EqualTo("Besaid - Beach"));
            Assert.That(model.RoomsByMap[70].ShortName, Is.EqualTo("Beach"));
            Assert.That(new RoomNode(1, "bsil0000", "/map/bsil/bsil00/", "bsil", "Area・Harbour", "besaid").ShortName, Is.EqualTo("Harbour"));
            Assert.That(model.RoomsByMap[71].Place, Is.EqualTo("Besaid - Beach"), "falls back to level place");
            Assert.That(model.RoomsByMap[70].RegionId, Is.EqualTo("besaid"));
            Assert.That(model.Edges.Count, Is.EqualTo(1));
            Assert.That(model.Edges[0].TwoWay, Is.True);
        }

        // ---- 3. Cache round-trip tests ----------------------------------------------------------------------------------

        [Test]
        public void CacheRoundTripPreservesRoomsAndEdgesAndRejectsMismatchedKeys()
        {
            var original = MakeSampleModel("v1|lang:us|vbf:12345:67890|exe:111:222");
            string path = RoomGraphData.CachePath(_tempDir);
            RoomGraphData.SaveCache(path, original);
            Assert.That(File.Exists(path), Is.True);

            var reloaded = RoomGraphData.TryLoadCache(path, original.CacheKey);
            Assert.That(reloaded, Is.Not.Null);
            Assert.That(reloaded.CacheKey, Is.EqualTo(original.CacheKey));
            Assert.That(reloaded.Language, Is.EqualTo(original.Language));
            Assert.That(reloaded.Rooms.Count, Is.EqualTo(original.Rooms.Count));
            Assert.That(reloaded.Edges.Count, Is.EqualTo(original.Edges.Count));
            for (int i = 0; i < original.Rooms.Count; i++)
            {
                var a = original.Rooms[i];
                var b = reloaded.Rooms[i];
                Assert.That(b.Map, Is.EqualTo(a.Map));
                Assert.That(b.EventName, Is.EqualTo(a.EventName));
                Assert.That(b.Level, Is.EqualTo(a.Level));
                Assert.That(b.Code, Is.EqualTo(a.Code));
                Assert.That(b.Place, Is.EqualTo(a.Place));
                Assert.That(b.RegionId, Is.EqualTo(a.RegionId));
                Assert.That(b.Exits, Is.EqualTo(a.Exits));
                Assert.That(b.ExternalExits, Is.EqualTo(a.ExternalExits));
            }
            for (int i = 0; i < original.Edges.Count; i++)
                Assert.That(reloaded.Edges[i], Is.EqualTo(original.Edges[i]));

            // Different game identity key must miss the cache so a new install rebuilds it.
            Assert.That(RoomGraphData.TryLoadCache(path, "v1|lang:us|vbf:99999:67890|exe:111:222"), Is.Null);
            // Corrupt file must return null cleanly without throwing.
            File.WriteAllText(path, "{ broken json");
            Assert.That(RoomGraphData.TryLoadCache(path, original.CacheKey), Is.Null);
        }

        [Test]
        public void CacheKeyUsesFileMetadataWithoutLeakingPaths()
        {
            string fakeGame = Path.Combine(_tempDir, "my-secret-path");
            Directory.CreateDirectory(Path.Combine(fakeGame, "data"));
            File.WriteAllText(Path.Combine(fakeGame, "FFX.exe"), "exe");
            File.WriteAllText(Path.Combine(fakeGame, "data", "FFX_Data.vbf"), "vbfdata");

            string key1 = RoomGraphData.ComputeCacheKey(fakeGame, "us");
            Assert.That(key1, Does.Not.Contain("my-secret-path"));
            Assert.That(key1, Does.Contain("lang:us"));
            Assert.That(key1, Does.Contain("vbf:7:"));
            Assert.That(key1, Does.Contain("exe:3:"));

            File.WriteAllText(Path.Combine(fakeGame, "data", "FFX_Data.vbf"), "vbfdata-updated");
            string key2 = RoomGraphData.ComputeCacheKey(fakeGame, "us");
            Assert.That(key2, Is.Not.EqualTo(key1), "modified archive invalidates cache key");
        }

        // ---- 4. Layout determinism & geometry invariants ----------------------------------------------------------------

        [Test]
        public void LayoutIsBitwiseDeterministicAndNonOverlapping()
        {
            var model = MakeSampleModel("det-key");
            var first = RoomGraphLayout.Compute(model);
            var second = RoomGraphLayout.Compute(model);

            Assert.That(first.Regions.Count, Is.EqualTo(second.Regions.Count));
            Assert.That(first.Bounds, Is.EqualTo(second.Bounds));
            for (int i = 0; i < first.Regions.Count; i++)
            {
                Assert.That(first.Regions[i].Info.Id, Is.EqualTo(second.Regions[i].Info.Id));
                Assert.That(first.Regions[i].Rect, Is.EqualTo(second.Regions[i].Rect));
            }
            foreach (var r in model.Rooms)
                Assert.That(first.Positions[r.Map], Is.EqualTo(second.Positions[r.Map]), $"room {r.Map} position");

            // No two region boxes overlap.
            for (int i = 0; i < first.Regions.Count; i++)
            {
                for (int j = i + 1; j < first.Regions.Count; j++)
                {
                    Assert.That(first.Regions[i].Rect.Overlaps(first.Regions[j].Rect), Is.False,
                        $"regions {first.Regions[i].Info.Id} and {first.Regions[j].Info.Id} overlap");
                }
            }

            // Every room sits inside its region box, and no two rooms in a region sit on top of each other.
            foreach (var box in first.Regions)
            {
                for (int i = 0; i < box.RoomMaps.Count; i++)
                {
                    Vector2 pi = first.Positions[box.RoomMaps[i]];
                    Assert.That(box.Rect.Contains(pi), Is.True, $"room {box.RoomMaps[i]} outside region {box.Info.Id}");
                    for (int j = i + 1; j < box.RoomMaps.Count; j++)
                    {
                        Vector2 pj = first.Positions[box.RoomMaps[j]];
                        Assert.That(Vector2.Distance(pi, pj), Is.GreaterThan(10f),
                            $"rooms {box.RoomMaps[i]} and {box.RoomMaps[j]} overlap in {box.Info.Id}");
                    }
                }
            }
        }

        // ---- 5. View, zoom-around-pointer, search, and UI state tests ---------------------------------------------------

        [Test]
        public void ViewBuildsOpensCentersOnCurrentRoomZoomsAroundPointerAndSearches()
        {
            _host = new GameObject("room-graph test");
            var view = _host.AddComponent<RoomGraphView>();
            var root = new VisualElement();
            Assert.That(view.Build(root), Is.True);

            var model = MakeSampleModel("ui-key");
            view.OpenForTest(model, currentMap: 70, is3D: false);
            Assert.That(view.IsOpen, Is.True);
            Assert.That(view.CurrentMap, Is.EqualTo(70));
            Assert.That(Vector2.Distance(view.Pan, view.Layout.Positions[70]), Is.LessThan(0.01f), "centered on current room");

            // Zoom around an off-center pointer must keep the world point under the pointer stationary.
            Vector2 viewSize = new Vector2(1280f, 674f);
            Vector2 pointer = new Vector2(900f, 220f);
            Vector2 worldBefore = RoomGraphView.ScreenToWorld(pointer, view.Pan, view.Zoom, viewSize);
            view.ZoomAt(pointer, 1.5f);
            Vector2 worldAfter = RoomGraphView.ScreenToWorld(pointer, view.Pan, view.Zoom, viewSize);
            Assert.That(Vector2.Distance(worldBefore, worldAfter), Is.LessThan(0.05f), "zoom anchors around pointer");

            // Search by map number and place name.
            var byMap = RoomGraphView.SearchRooms(model, "70");
            Assert.That(byMap.Count, Is.GreaterThanOrEqualTo(1));
            Assert.That(byMap[0].Map, Is.EqualTo(70));

            var byPlace = RoomGraphView.SearchRooms(model, "Kilika");
            Assert.That(byPlace.Count, Is.GreaterThanOrEqualTo(2));

            // Hover and selection cards.
            view.HoverRoomForTest(70);
            Assert.That(view.HoverCardVisible, Is.True);
            view.SelectRoom(70);
            Assert.That(view.DetailsCardVisible, Is.True);

            view.Close();
            Assert.That(view.IsOpen, Is.False);
            Assert.That(view.HoverCardVisible, Is.False);
            Assert.That(root.Q("room-graph-layer").style.display.value, Is.EqualTo(DisplayStyle.None));
        }

        // ---- 6. Room warp button state, entrance picker, and stall-tracker tests (lane B66) -----------------------------

        [Test]
        public void EntrancesParseFromExitsJsonAndRoundTripThroughCache()
        {
            string catalogue = @"{
                ""languages"": [""us""],
                ""levels"": [
                    {
                        ""kind"": ""field"",
                        ""level"": ""/map/bsil/bsil00/"",
                        ""code"": ""bsil"",
                        ""place"": { ""us"": ""Besaid - Beach"" },
                        ""events"": [
                            { ""name"": ""bsil0000"", ""map"": 70, ""place"": { ""us"": ""Besaid - Beach"" } },
                            { ""name"": ""bsvr0000"", ""map"": 17, ""place"": { ""us"": ""Besaid Village"" } }
                        ]
                    }
                ]
            }";
            string exits = @"{ ""maps"": { ""70"": [17], ""17"": [70] }, ""entrances"": { ""70"": [2, 0, 2], ""17"": [1] } }";

            var model = RoomGraphData.ParseCatalogueAndExits(catalogue, exits, "us", "v2|lang:us");
            Assert.That(model.RoomsByMap[70].Entrances, Is.EqualTo(new[] { 0, 2 }));
            Assert.That(model.RoomsByMap[17].Entrances, Is.EqualTo(new[] { 1 }));

            Assert.That(RoomWarpRules.PickerEntrances(model.RoomsByMap[70]), Is.EqualTo(new[] { 0, 2 }));
            Assert.That(RoomWarpRules.DefaultEntrance(model.RoomsByMap[70]), Is.EqualTo(0));
            Assert.That(RoomWarpRules.PickerEntrances(model.RoomsByMap[17]), Is.Empty, "single entrance hides picker");
            Assert.That(RoomWarpRules.DefaultEntrance(model.RoomsByMap[17]), Is.EqualTo(0), "single entrance defaults to 0");

            string path = RoomGraphData.CachePath(_tempDir);
            RoomGraphData.SaveCache(path, model);
            var reloaded = RoomGraphData.TryLoadCache(path, model.CacheKey);
            Assert.That(reloaded, Is.Not.Null);
            Assert.That(reloaded.RoomsByMap[70].Entrances, Is.EqualTo(new[] { 0, 2 }));
            Assert.That(reloaded.RoomsByMap[17].Entrances, Is.EqualTo(new[] { 1 }));
        }

        [Test]
        public void WarpButtonReflectsRefusalShowsEntrancePickerOnlyWhenMultipleAndClosesGraphOnPress()
        {
            _host = new GameObject("room-warp ui test");
            var view = _host.AddComponent<RoomGraphView>();
            var root = new VisualElement();
            Assert.That(view.Build(root), Is.True);

            var rooms = new[]
            {
                new RoomNode(70, "bsil0000", "/map/bsil/bsil00/", "bsil", "Besaid - Beach", "besaid"),
                new RoomNode(17, "bsvr0000", "/map/bsvr/bsvr00/", "bsvr", "Besaid Village", "besaid"),
            };
            var exits = new Dictionary<int, IReadOnlyList<int>> { { 70, new[] { 17 } }, { 17, new[] { 70 } } };
            var entrances = new Dictionary<int, IReadOnlyList<int>> { { 70, new[] { 0, 2, 4 } }, { 17, new[] { 0 } } };
            var model = RoomGraphData.BuildModel("warp-ui-key", "us", rooms, exits, entrances);

            string refusal = "cannot warp during a battle";
            int requestedMap = -1, requestedEntrance = -1;
            view.WarpCheckOverride = (m, e) => refusal;
            view.WarpRequestOverride = (m, e) => { requestedMap = m; requestedEntrance = e; return true; };

            view.OpenForTest(model, currentMap: 70);
            view.SelectRoom(70);
            Assert.That(view.WarpButton.enabledSelf, Is.False, "greyed while refused");
            Assert.That(view.WarpReasonLabel.text, Is.EqualTo("cannot warp during a battle"));
            Assert.That(view.WarpReasonLabel.style.display.value, Is.Not.EqualTo(DisplayStyle.None));
            Assert.That(view.EntrancePickerRow.style.display.value, Is.Not.EqualTo(DisplayStyle.None), "multiple entrances show picker");
            Assert.That(view.SelectedEntrance, Is.EqualTo(0));
            Assert.That(view.WarpWarningLabel.text, Does.Contain("it can change story progress"));
            Assert.That(view.WarpWarningLabel.text, Does.Contain("load a save from before the warp"));
            Assert.That(view.TriggerWarpForTest(), Is.False, "refused warp does not fire");

            // Single-entrance room hides picker and uses entrance 0.
            view.SelectRoom(17);
            Assert.That(view.EntrancePickerRow.style.display.value, Is.EqualTo(DisplayStyle.None));
            Assert.That(view.SelectedEntrance, Is.EqualTo(0));

            // Clear refusal: button enables, pressing closes the graph and requests the jump.
            refusal = null;
            view.SelectRoom(70);
            view.SelectEntranceForTest(2);
            Assert.That(view.WarpButton.enabledSelf, Is.True);
            Assert.That(view.WarpReasonLabel.style.display.value, Is.EqualTo(DisplayStyle.None));
            Assert.That(view.TriggerWarpForTest(), Is.True);
            Assert.That(view.IsOpen, Is.False, "pressing Warp closes the room graph");
            Assert.That(requestedMap, Is.EqualTo(70));
            Assert.That(requestedEntrance, Is.EqualTo(2));
            Assert.That(view.WarpTracker.Status, Is.EqualTo(RoomWarpStatus.Pending));
        }

        [Test]
        public void WarpTrackerArrivesWithControlAndEnforcesStallAndTimeoutRules()
        {
            // 1. Happy path: room changes from 70 -> 17 and leader regains control.
            var t = new RoomWarpTracker();
            t.Start(targetMap: 17, entrance: 0, targetName: "Besaid Village", fromMap: 70, startUpdate: 100, startEventFrame: 50, nowSeconds: 10.0);
            Assert.That(t.Tick(new RoomWarpSample(101, 70, 51, playerControl: false, mapChange: true, sceneLoading: false, battle: false), 10.5), Is.EqualTo(RoomWarpStatus.Pending));
            Assert.That(t.Tick(new RoomWarpSample(110, 17, 1, playerControl: false, mapChange: false, sceneLoading: true, battle: false), 11.2), Is.EqualTo(RoomWarpStatus.Pending));
            Assert.That(t.Tick(new RoomWarpSample(120, 17, 12, playerControl: true, mapChange: false, sceneLoading: false, battle: false), 12.0), Is.EqualTo(RoomWarpStatus.Arrived));
            Assert.That(t.Message, Does.Contain("#17"));
            Assert.That(t.Message, Does.Contain("2.0 s"));

            // 2. 5 s game-update stall fails immediately.
            var stalled = new RoomWarpTracker();
            stalled.Start(17, 0, "Besaid Village", 70, 200, 10, 100.0);
            Assert.That(stalled.Tick(new RoomWarpSample(200, 70, 10, false, true, false, false), 104.9), Is.EqualTo(RoomWarpStatus.Pending));
            Assert.That(stalled.Tick(new RoomWarpSample(200, 70, 10, false, true, false, false), 105.0), Is.EqualTo(RoomWarpStatus.Failed));
            Assert.That(stalled.Message, Does.Contain("no game update for 5 s"));

            // 3. 10 s arrival timeout when room never reaches target (even while updates keep ticking).
            var timedOut = new RoomWarpTracker();
            timedOut.Start(17, 0, "Besaid Village", 70, 300, 10, 200.0);
            Assert.That(timedOut.Tick(new RoomWarpSample(310, 70, 20, true, false, false, false), 204.0), Is.EqualTo(RoomWarpStatus.Pending));
            Assert.That(timedOut.Tick(new RoomWarpSample(320, 70, 30, true, false, false, false), 208.0), Is.EqualTo(RoomWarpStatus.Pending));
            Assert.That(timedOut.Tick(new RoomWarpSample(330, 70, 40, true, false, false, false), 210.0), Is.EqualTo(RoomWarpStatus.Failed));
            Assert.That(timedOut.Message, Does.Contain("10 s"));
            Assert.That(timedOut.Message, Does.Contain("never changed"));

            // 4. Arrived in target room, loaded, but leader never regains control for 5 s (stuck event/dialog).
            var noCtrl = new RoomWarpTracker();
            noCtrl.Start(17, 0, "Besaid Village", 70, 400, 10, 300.0);
            Assert.That(noCtrl.Tick(new RoomWarpSample(410, 17, 5, false, false, false, false), 301.0), Is.EqualTo(RoomWarpStatus.Pending));
            Assert.That(noCtrl.Tick(new RoomWarpSample(450, 17, 45, false, false, false, false), 305.5), Is.EqualTo(RoomWarpStatus.Pending));
            Assert.That(noCtrl.Tick(new RoomWarpSample(460, 17, 55, false, false, false, false), 306.0), Is.EqualTo(RoomWarpStatus.Failed));
            Assert.That(noCtrl.Message, Does.Contain("regain control"));

            // 5. Same-room warp waits for transition before declaring arrival.
            var same = new RoomWarpTracker();
            same.Start(70, 2, "Besaid - Beach", 70, 500, 80, 400.0);
            Assert.That(same.Tick(new RoomWarpSample(501, 70, 81, true, false, false, false), 400.2), Is.EqualTo(RoomWarpStatus.Pending), "must not arrive before transition starts");
            Assert.That(same.Tick(new RoomWarpSample(505, 70, 82, false, true, false, false), 400.5), Is.EqualTo(RoomWarpStatus.Pending));
            Assert.That(same.Tick(new RoomWarpSample(520, 70, 10, true, false, false, false), 401.5), Is.EqualTo(RoomWarpStatus.Arrived));

            // 6. The target's script moves on to a third room (Omega Ruins 258 -> 271): an arrival naming both, once the
            //    leader holds control there for a second; a passing third room doesn't count.
            var redirect = new RoomWarpTracker();
            redirect.Start(258, 0, "Omega Ruins", 18, 700, 10, 600.0);
            Assert.That(redirect.Tick(new RoomWarpSample(701, 18, 11, false, true, false, false), 600.2), Is.EqualTo(RoomWarpStatus.Pending));
            Assert.That(redirect.Tick(new RoomWarpSample(710, 258, 1, false, false, true, false), 601.0), Is.EqualTo(RoomWarpStatus.Pending));
            Assert.That(redirect.Tick(new RoomWarpSample(720, 271, 5, true, false, false, false), 602.0), Is.EqualTo(RoomWarpStatus.Pending));
            Assert.That(redirect.Tick(new RoomWarpSample(725, 271, 10, true, false, false, false), 602.5), Is.EqualTo(RoomWarpStatus.Pending));
            Assert.That(redirect.Tick(new RoomWarpSample(735, 271, 20, true, false, false, false), 603.0), Is.EqualTo(RoomWarpStatus.Arrived));
            Assert.That(redirect.RedirectedTo, Is.EqualTo(271));
            Assert.That(redirect.Message, Does.Contain("#258").And.Contain("moved on to #271"));
            var passing = new RoomWarpTracker();
            passing.Start(17, 0, "Besaid Village", 70, 800, 10, 700.0);
            Assert.That(passing.Tick(new RoomWarpSample(801, 69, 1, true, false, false, false), 700.5), Is.EqualTo(RoomWarpStatus.Pending));
            Assert.That(passing.Tick(new RoomWarpSample(805, 17, 1, false, true, false, false), 701.2), Is.EqualTo(RoomWarpStatus.Pending), "left the third room before it settled");
            Assert.That(passing.RedirectedTo, Is.EqualTo(-1));

            // 7. Native refusal / host error fails immediately.
            var natErr = new RoomWarpTracker();
            natErr.Start(17, 0, "Besaid Village", 70, 600, 10, 500.0);
            Assert.That(natErr.Tick(new RoomWarpSample(601, 70, 11, true, false, false, false, nativeError: "field menu is open"), 500.1), Is.EqualTo(RoomWarpStatus.Failed));
            Assert.That(natErr.Message, Does.Contain("field menu is open"));
        }

        // ---- 7. Keyboard & pad navigation, card rows, search, and hints (lane B72) --------------------------------------

        [Test]
        public void DirectionPickingFindsNearestInEachDirectionHandlesTiesAndEmptyCones()
        {
            // Fixed screen/world layout (+X right, +Y down, -Y up):
            var positions = new Dictionary<int, Vector2>
            {
                { 10, new Vector2(0f, 0f) },        // origin
                { 11, new Vector2(80f, 10f) },      // nearest right (within ±45°)
                { 12, new Vector2(200f, 0f) },      // farther right
                { 13, new Vector2(-60f, -20f) },    // nearest left (within ±45°)
                { 14, new Vector2(15f, -90f) },     // nearest up (-Y)
                { 15, new Vector2(-10f, 110f) },    // nearest down (+Y)
                { 16, new Vector2(40f, 95f) },      // ~67° from right (outside right cone, inside down cone, nearer than 15)
            };

            Assert.That(RoomGraphNavigation.PickNearestInDirection(10, positions, Vector2.right), Is.EqualTo(11), "nearest right");
            Assert.That(RoomGraphNavigation.PickNearestInDirection(10, positions, Vector2.left), Is.EqualTo(13), "nearest left");
            Assert.That(RoomGraphNavigation.PickNearestInDirection(10, positions, Vector2.down), Is.EqualTo(14), "nearest up (-Y)");
            Assert.That(RoomGraphNavigation.PickNearestInDirection(10, positions, Vector2.up), Is.EqualTo(16), "nearest down (+Y, 16 is closer than 15 and within ±45°)");

            // From the rightmost node (12), nothing lies further right.
            Assert.That(RoomGraphNavigation.PickNearestInDirection(12, positions, Vector2.right), Is.EqualTo(-1), "no room that way");

            // From the leftmost node (13), nothing lies further left.
            Assert.That(RoomGraphNavigation.PickNearestInDirection(13, positions, Vector2.left), Is.EqualTo(-1), "no room left of leftmost");

            // Tie-breaking 1: exact same distance -> tighter angle wins.
            var angleTie = new Dictionary<int, Vector2>
            {
                { 1, new Vector2(0f, 0f) },
                { 2, new Vector2(100f * Mathf.Cos(30f * Mathf.Deg2Rad), 100f * Mathf.Sin(30f * Mathf.Deg2Rad)) },
                { 3, new Vector2(100f, 0f) }, // exact 0° alignment
            };
            Assert.That(RoomGraphNavigation.PickNearestInDirection(1, angleTie, Vector2.right), Is.EqualTo(3), "exact alignment wins distance tie");

            // Tie-breaking 2: exact same distance and symmetric angle -> lowest map ID wins deterministically.
            var symTie = new Dictionary<int, Vector2>
            {
                { 1, new Vector2(0f, 0f) },
                { 50, new Vector2(100f, -50f) },
                { 20, new Vector2(100f, 50f) },
            };
            Assert.That(RoomGraphNavigation.PickNearestInDirection(1, symTie, Vector2.right), Is.EqualTo(20), "lowest map ID breaks symmetric tie");

            // Invalid origin or zero direction returns -1.
            Assert.That(RoomGraphNavigation.PickNearestInDirection(999, positions, Vector2.right), Is.EqualTo(-1));
            Assert.That(RoomGraphNavigation.PickNearestInDirection(10, positions, Vector2.zero), Is.EqualTo(-1));
        }

        [Test]
        public void ViewFollowsSelectionWhenNearViewportEdge()
        {
            Vector2 viewSize = new Vector2(1280f, 720f);
            Vector2 pan = Vector2.zero;
            float zoom = 1f;

            // Well inside the viewport: pan stays unchanged.
            Vector2 centered = RoomGraphNavigation.EnsureVisiblePan(new Vector2(50f, -40f), pan, zoom, viewSize);
            Assert.That(centered, Is.EqualTo(pan));

            // Far past the right edge: pan shifts right so point sits inside safe margin.
            Vector2 farRight = new Vector2(900f, 0f);
            Vector2 newPan = RoomGraphNavigation.EnsureVisiblePan(farRight, pan, zoom, viewSize);
            Assert.That(newPan.x, Is.GreaterThan(pan.x));
            Vector2 screenAfter = RoomGraphView.WorldToScreen(farRight, newPan, zoom, viewSize);
            Assert.That(screenAfter.x, Is.LessThanOrEqualTo(viewSize.x - 100f));
            Assert.That(screenAfter.x, Is.GreaterThanOrEqualTo(100f));

            // Far past top-left: pan shifts up-left.
            Vector2 farTopLeft = new Vector2(-800f, -500f);
            Vector2 panTL = RoomGraphNavigation.EnsureVisiblePan(farTopLeft, pan, zoom, viewSize);
            Vector2 spTL = RoomGraphView.WorldToScreen(farTopLeft, panTL, zoom, viewSize);
            Assert.That(spTL.x, Is.GreaterThanOrEqualTo(48f));
            Assert.That(spTL.y, Is.GreaterThanOrEqualTo(44f));
        }

        [Test]
        public void CardRowWalkingEntranceCycleLinkSelectionAndSearchWorkThroughView()
        {
            _host = new GameObject("room-graph nav test");
            var view = _host.AddComponent<RoomGraphView>();
            var root = new VisualElement();
            Assert.That(view.Build(root), Is.True);

            var rooms = new[]
            {
                new RoomNode(70, "bsil0000", "/map/bsil/bsil00/", "bsil", "Besaid - Beach", "besaid"),
                new RoomNode(17, "bsvr0000", "/map/bsvr/bsvr00/", "bsvr", "Besaid Village", "besaid"),
                new RoomNode(45, "ptkl0000", "/map/ptkl/ptkl00/", "ptkl", "Kilika - Port", "kilika"),
            };
            var exits = new Dictionary<int, IReadOnlyList<int>>
            {
                { 70, new[] { 17 } },
                { 17, new[] { 70 } },
                { 45, new[] { 70 } }, // one-way incoming into 70
            };
            var entrances = new Dictionary<int, IReadOnlyList<int>>
            {
                { 70, new[] { 0, 2, 4 } },
                { 17, new[] { 0 } },
                { 45, new[] { 0 } },
            };
            var model = RoomGraphData.BuildModel("nav-key", "us", rooms, exits, entrances);
            view.WarpCheckOverride = (m, e) => null;

            // Open starts with current room selected and hover card shown.
            view.OpenForTest(model, currentMap: 70);
            Assert.That(view.CursorMap, Is.EqualTo(70));
            Assert.That(view.HoverCardVisible, Is.True);
            Assert.That(view.DetailsCardVisible, Is.False);
            Assert.That(view.InputState, Is.EqualTo(RoomGraphInputState.Graph));

            // Pin details card for selected room -> starts focused on Warp here; Entrance is above, links below.
            view.OpenCardForCursor();
            Assert.That(view.DetailsCardVisible, Is.True);
            Assert.That(view.InputState, Is.EqualTo(RoomGraphInputState.Card));
            Assert.That(view.CardRowCount, Is.EqualTo(4), "Entrance, Warp, Exit #17, One-way incoming #45");
            Assert.That(view.FocusedCardRowKind, Is.EqualTo(RoomGraphCardRowKind.Warp));

            // Walk up to Entrance row and cycle entrances forward and backward.
            view.StepCardRow(-1);
            Assert.That(view.FocusedCardRowKind, Is.EqualTo(RoomGraphCardRowKind.Entrance));
            Assert.That(view.SelectedEntrance, Is.EqualTo(0));
            view.StepEntrance(1);
            Assert.That(view.SelectedEntrance, Is.EqualTo(2));
            view.StepEntrance(1);
            Assert.That(view.SelectedEntrance, Is.EqualTo(4));
            view.StepEntrance(1);
            Assert.That(view.SelectedEntrance, Is.EqualTo(0), "wraps around forward");
            view.StepEntrance(-1);
            Assert.That(view.SelectedEntrance, Is.EqualTo(4), "wraps around backward");

            // Walk down past Warp to Exit #17, then apply it to select room 17.
            view.StepCardRow(1);
            Assert.That(view.FocusedCardRowKind, Is.EqualTo(RoomGraphCardRowKind.Warp));
            view.StepCardRow(1);
            Assert.That(view.FocusedCardRowKind, Is.EqualTo(RoomGraphCardRowKind.Link));
            Assert.That(view.FocusedCardRowTargetMap, Is.EqualTo(17));
            view.ApplyFocusedCardRow();
            Assert.That(view.SelectedMap, Is.EqualTo(17));
            Assert.That(view.CursorMap, Is.EqualTo(17));
            Assert.That(view.CardRowCount, Is.EqualTo(2), "single-entrance room 17 has Warp + Exit #70");
            Assert.That(view.FocusedCardRowKind, Is.EqualTo(RoomGraphCardRowKind.Warp));

            // First Esc (UnpinCard) closes details card and returns to Graph mode with hover card on cursor room.
            view.UnpinCard();
            Assert.That(view.DetailsCardVisible, Is.False);
            Assert.That(view.IsOpen, Is.True);
            Assert.That(view.InputState, Is.EqualTo(RoomGraphInputState.Graph));
            Assert.That(view.CursorMap, Is.EqualTo(17));
            Assert.That(view.HoverCardVisible, Is.True);

            // Search focus, walk matches with down/up, confirm jumps and opens card.
            view.FocusSearch(fromSlash: true);
            Assert.That(view.InputState, Is.EqualTo(RoomGraphInputState.Search));
            view.SetSearchQueryForTest("Besaid");
            Assert.That(view.SearchMatches.Count, Is.EqualTo(2));
            Assert.That(view.SearchMatchIndex, Is.EqualTo(0));
            view.StepSearchMatch(1);
            Assert.That(view.SearchMatchIndex, Is.EqualTo(1));
            int chosenMap = view.SearchMatches[1].Map;
            Assert.That(view.ConfirmSearchMatch(), Is.True);
            Assert.That(view.InputState, Is.EqualTo(RoomGraphInputState.Card));
            Assert.That(view.SelectedMap, Is.EqualTo(chosenMap));
            Assert.That(view.FocusedCardRowKind, Is.EqualTo(RoomGraphCardRowKind.Warp));
        }

        [Test]
        public void HintTextMatchesEachStateAndInputDevice()
        {
            // Pure HintText checks across Graph / Card / Search and Keyboard / Xbox / PlayStation.
            string kbGraph = RoomGraphNavigation.HintText(RoomGraphInputState.Graph, PromptDevice.Keyboard);
            Assert.That(kbGraph, Does.Contain("WASD").And.Contain("Enter").And.Contain("/: search").And.Contain("Esc: close"));

            string kbCardNoEnt = RoomGraphNavigation.HintText(RoomGraphInputState.Card, PromptDevice.Keyboard, hasEntrancePicker: false);
            Assert.That(kbCardNoEnt, Does.Contain("↑↓: rows").And.Contain("Enter: apply").And.Contain("Esc: back"));
            Assert.That(kbCardNoEnt, Does.Not.Contain("entrance"));

            string kbCardEnt = RoomGraphNavigation.HintText(RoomGraphInputState.Card, PromptDevice.Keyboard, hasEntrancePicker: true);
            Assert.That(kbCardEnt, Does.Contain("←→: entrance").And.Contain("Enter: apply"));

            string kbSearch = RoomGraphNavigation.HintText(RoomGraphInputState.Search, PromptDevice.Keyboard);
            Assert.That(kbSearch, Does.Contain("↑↓: matches").And.Contain("Enter: jump").And.Contain("Esc: cancel"));

            string xboxGraph = RoomGraphNavigation.HintText(RoomGraphInputState.Graph, PromptDevice.Xbox);
            Assert.That(xboxGraph, Does.Contain("LT/RT: zoom").And.Contain("A: card").And.Contain("Y: search").And.Contain("X: fit").And.Contain("RB: current").And.Contain("B: close"));

            string psGraph = RoomGraphNavigation.HintText(RoomGraphInputState.Graph, PromptDevice.PlayStation);
            Assert.That(psGraph, Does.Contain("L2/R2: zoom").And.Contain("×: card").And.Contain("Δ: search").And.Contain("□: fit").And.Contain("R1: current").And.Contain("○: close"));

            string psCard = RoomGraphNavigation.HintText(RoomGraphInputState.Card, PromptDevice.PlayStation, hasEntrancePicker: true);
            Assert.That(psCard, Does.Contain("×: apply").And.Contain("○: back").And.Contain("←→: entrance").And.Contain("L1: 3D"));
            string psCard3d = RoomGraphNavigation.HintText(RoomGraphInputState.Card, PromptDevice.PlayStation, hasEntrancePicker: false, is3D: true);
            Assert.That(psCard3d, Does.Contain("L1: 2D"));

            string xboxSearch = RoomGraphNavigation.HintText(RoomGraphInputState.Search, PromptDevice.Xbox);
            Assert.That(xboxSearch, Does.Contain("A: jump").And.Contain("B: cancel"));

            // Live view hint label reflects state, 2D/3D mode, & device transitions.
            _host = new GameObject("room-graph hint test");
            var view = _host.AddComponent<RoomGraphView>();
            var root = new VisualElement();
            Assert.That(view.Build(root), Is.True);
            view.OpenForTest(MakeSampleModel("hint-key"), currentMap: 70, is3D: false);
            view.SetPromptDeviceForTest(PromptDevice.Keyboard);
            Assert.That(view.HintLabel.text, Is.EqualTo(kbGraph));

            view.SetPromptDeviceForTest(PromptDevice.Xbox);
            Assert.That(view.HintLabel.text, Is.EqualTo(xboxGraph));

            view.OpenCardForCursor();
            Assert.That(view.HintLabel.text, Is.EqualTo(RoomGraphNavigation.HintText(RoomGraphInputState.Card, PromptDevice.Xbox, hasEntrancePicker: false, is3D: false)));

            view.FocusSearch();
            Assert.That(view.HintLabel.text, Is.EqualTo(xboxSearch));

            // 3D mode hints include map-viewer pan/orbit bindings and Tab/LB switch to 2D.
            string kb3d = RoomGraphNavigation.HintText(RoomGraphInputState.Graph, PromptDevice.Keyboard, hasEntrancePicker: false, is3D: true);
            Assert.That(kb3d, Does.Contain("L-drag: pan").And.Contain("R-drag/Q/E: orbit").And.Contain("Wheel").And.Contain("Tab: 2D"));
            string xbox3d = RoomGraphNavigation.HintText(RoomGraphInputState.Graph, PromptDevice.Xbox, hasEntrancePicker: false, is3D: true);
            Assert.That(xbox3d, Does.Contain("R-stick: orbit").And.Contain("LB: 2D"));
            string ps3d = RoomGraphNavigation.HintText(RoomGraphInputState.Graph, PromptDevice.PlayStation, hasEntrancePicker: false, is3D: true);
            Assert.That(ps3d, Does.Contain("R-stick: orbit").And.Contain("L1: 2D"));
        }

        // ---- 8. 3D layout, orbit camera, lock rules, and 3D/2D mode switching (lane B137) -------------------------------

        [Test]
        public void Layout3DPlacesEveryRoomWithoutOverlapAndPreservesSpiraGeography()
        {
            var rooms = new[]
            {
                new RoomNode(70,  "bsil0000", "/map/bsil/bsil00/", "bsil", "Besaid - Beach",       "besaid"),
                new RoomNode(17,  "bsvr0000", "/map/bsvr/bsvr00/", "bsvr", "Besaid Village",       "besaid"),
                new RoomNode(19,  "bsil0100", "/map/bsil/bsil01/", "bsil", "Besaid - Port",        "besaid"),
                new RoomNode(20,  "bsil0200", "/map/bsil/bsil02/", "bsil", "Besaid - Valley",      "besaid"),
                new RoomNode(21,  "bsil0300", "/map/bsil/bsil03/", "bsil", "Besaid - Promontory",  "besaid"),
                new RoomNode(45,  "ptkl0000", "/map/ptkl/ptkl00/", "ptkl", "Kilika - Port",        "kilika"),
                new RoomNode(46,  "klyt0000", "/map/klyt/klyt00/", "klyt", "Kilika Woods",         "kilika"),
                new RoomNode(104, "luca0100", "/map/luca/luca01/", "luca", "Luca - Square",        "luca"),
                new RoomNode(223, "nagi0000", "/map/nagi/nagi00/", "nagi", "Calm Lands",           "calm-lands"),
                new RoomNode(244, "mtgz0000", "/map/mtgz/mtgz00/", "mtgz", "Mt. Gagazet",          "gagazet"),
                new RoomNode(313, "zkrn0000", "/map/zkrn/zkrn00/", "zkrn", "Zanarkand Ruins",      "zanarkand"),
                new RoomNode(194, "hiku0000", "/map/hiku/hiku00/", "hiku", "Airship - Bridge",     "airship"),
            };
            var exits = new Dictionary<int, IReadOnlyList<int>>
            {
                { 70,  new[] { 19, 20 } },
                { 19,  new[] { 70, 45 } },
                { 20,  new[] { 70, 21 } },
                { 21,  new[] { 20, 17 } },
                { 17,  new[] { 21 } },
                { 45,  new[] { 46, 104 } },
                { 46,  new[] { 45 } },
                { 104, new[] { 223 } },
                { 223, new[] { 244 } },
                { 244, new[] { 313 } },
                { 313, Array.Empty<int>() },
                { 194, Array.Empty<int>() },
            };
            var model = RoomGraphData.BuildModel("3d-geo-key", "us", rooms, exits);
            var layout2D = RoomGraphLayout.Compute(model);
            var first = RoomGraphLayout3D.Compute(model, layout2D);
            var second = RoomGraphLayout3D.Compute(model, layout2D);

            // Bitwise deterministic and every room placed.
            Assert.That(first.Positions.Count, Is.EqualTo(model.Rooms.Count));
            foreach (var r in model.Rooms)
            {
                Assert.That(first.Positions.ContainsKey(r.Map), Is.True, $"room {r.Map} placed");
                Assert.That(first.Positions[r.Map], Is.EqualTo(second.Positions[r.Map]), $"room {r.Map} deterministic");
            }

            // No two nodes sit on top of each other in 3D space.
            for (int i = 0; i < model.Rooms.Count; i++)
            {
                Vector3 pi = first.Positions[model.Rooms[i].Map];
                for (int j = i + 1; j < model.Rooms.Count; j++)
                {
                    Vector3 pj = first.Positions[model.Rooms[j].Map];
                    Assert.That(Vector3.Distance(pi, pj), Is.GreaterThanOrEqualTo(RoomGraphLayout3D.MinNodeSeparation - 0.05f),
                        $"rooms {model.Rooms[i].Map} and {model.Rooms[j].Map} must not overlap in 3D");
                }
            }

            // Spira geography preserved (+X East, +Z North, +Y Elevation).
            var besaid = first.RegionsById["besaid"];
            var kilika = first.RegionsById["kilika"];
            var luca = first.RegionsById["luca"];
            var calm = first.RegionsById["calm-lands"];
            var gagazet = first.RegionsById["gagazet"];
            var zanarkand = first.RegionsById["zanarkand"];
            var airship = first.RegionsById["airship"];

            Assert.That(besaid.Center.x, Is.LessThan(kilika.Center.x), "Besaid is west of Kilika");
            Assert.That(besaid.Center.z, Is.LessThan(kilika.Center.z), "Besaid is south of Kilika");
            Assert.That(luca.Center.z, Is.GreaterThan(kilika.Center.z), "Luca is north of Kilika");
            Assert.That(gagazet.Center.z, Is.GreaterThan(calm.Center.z), "Gagazet is north of Calm Lands");
            Assert.That(zanarkand.Center.z, Is.GreaterThan(gagazet.Center.z), "Zanarkand is north of Gagazet");
            Assert.That(gagazet.BaseY, Is.GreaterThan(besaid.BaseY), "Mt. Gagazet is higher than Besaid");
            Assert.That(airship.BaseY, Is.GreaterThan(gagazet.BaseY), "Airship floats above the mountains");
        }

        [Test]
        public void OrbitCameraFramesZoomLevelsClampsAnglesAndPicksProjectedRooms()
        {
            var model = MakeSampleModel("orbit-key");
            var layout2D = RoomGraphLayout.Compute(model);
            var layout3D = RoomGraphLayout3D.Compute(model, layout2D);
            var cam = new RoomGraphOrbitCamera();
            Vector2 viewSize = new Vector2(1920f, 1034f);

            // FitWorld -> Spira overview zoom level.
            cam.FitWorld(layout3D.WorldBounds, viewSize.x / viewSize.y, immediate: true);
            Assert.That(cam.ZoomLevel, Is.EqualTo(RoomGraphZoomLevel.Spira));

            // FocusRegion -> Region zoom level.
            cam.FocusRegion(layout3D.RegionsById["besaid"], viewSize.x / viewSize.y, immediate: true);
            Assert.That(cam.ZoomLevel, Is.EqualTo(RoomGraphZoomLevel.Region));

            // FocusRoom -> Room zoom level, and the focused room projects to the center and hit-tests cleanly.
            Vector3 roomPos = layout3D.Positions[70];
            cam.FocusRoom(roomPos, RoomGraphOrbitCamera.DefaultRoomDistance, immediate: true);
            Assert.That(cam.ZoomLevel, Is.EqualTo(RoomGraphZoomLevel.Room));
            Assert.That(cam.WorldToCanvas(roomPos, viewSize, out Vector2 sp, out float depth), Is.True);
            Assert.That(depth, Is.GreaterThan(1f));
            Assert.That(Vector2.Distance(sp, viewSize * 0.5f), Is.LessThan(2f), "focused room projects to canvas center");
            Assert.That(cam.FindRoomAtCanvasPos(layout3D, sp, viewSize), Is.EqualTo(70), "hit-test finds projected room");

            // Pitch & zoom clamping.
            cam.OrbitBy(45f, 500f);
            cam.SnapImmediate();
            Assert.That(cam.PitchDeg, Is.EqualTo(RoomGraphOrbitCamera.MaxPitchDeg).Within(0.01f));
            cam.OrbitBy(0f, -500f);
            cam.SnapImmediate();
            Assert.That(cam.PitchDeg, Is.EqualTo(RoomGraphOrbitCamera.MinPitchDeg).Within(0.01f));
            cam.ZoomByFactor(1000f);
            cam.SnapImmediate();
            Assert.That(cam.Distance, Is.EqualTo(RoomGraphOrbitCamera.MinDistance).Within(0.01f));
        }

        [Test]
        public void LockRulesEvaluateConditionsVisitedAirshipAndRefusedAndRoundTripCache()
        {
            string catalogue = @"{
                ""languages"": [""us""],
                ""levels"": [
                    {
                        ""kind"": ""field"",
                        ""level"": ""/map/bsil/bsil00/"",
                        ""code"": ""bsil"",
                        ""place"": { ""us"": ""Besaid - Beach"" },
                        ""events"": [
                            { ""name"": ""bsil0000"", ""map"": 70, ""place"": { ""us"": ""Besaid - Beach"" } },
                            { ""name"": ""bsvr0000"", ""map"": 17, ""place"": { ""us"": ""Besaid Village"" } },
                            { ""name"": ""ptkl0000"", ""map"": 139, ""place"": { ""us"": ""Kilika - Port"" } },
                            { ""name"": ""luca0100"", ""map"": 104, ""place"": { ""us"": ""Luca - Square"" } }
                        ]
                    }
                ]
            }";
            string exits = @"{
                ""maps"": { ""70"": [17, 139, 104], ""17"": [70], ""139"": [], ""104"": [] },
                ""entrances"": { ""70"": [0], ""17"": [0] },
                ""conditions"": {
                    ""70"": {
                        ""17"": { ""kind"": ""always"" },
                        ""139"": { ""kind"": ""story"", ""open"": [[200, 299]] },
                        ""104"": { ""kind"": ""story_partial"", ""open"": [], ""possible"": [[400, 65535]] }
                    },
                    ""17"": {
                        ""70"": { ""kind"": ""unknown"" }
                    }
                }
            }";

            var model = RoomGraphData.ParseCatalogueAndExits(catalogue, exits, "us", "v3|lang:us");
            string path = RoomGraphData.CachePath(_tempDir);
            RoomGraphData.SaveCache(path, model);
            var reloaded = RoomGraphData.TryLoadCache(path, model.CacheKey);
            Assert.That(reloaded, Is.Not.Null);

            var live = new RoomGraphLiveState();
            live.SetRefusedRooms(RoomGraphLiveState.ParseRefusedRoomsJson(@"{""104"":""room 104 refused in test""}"));
            var save = RoomGraphSaveSnapshot.ParseJson(@"{
                ""currentMap"": 70, ""lastMap"": 17, ""savedMap"": 70, ""savedLastMap"": 0,
                ""lastSaveSphereMap"": 17, ""storyProgress"": 118, ""playTime"": 500,
                ""airshipDestinations"": 1, ""affectionRooms"": [17, 70]
            }");
            live.ApplySaveSnapshot(save);

            // Visit & refusal states.
            Assert.That(live.VisitStateOf(70), Is.EqualTo(RoomVisitState.Current));
            Assert.That(live.VisitStateOf(17), Is.EqualTo(RoomVisitState.Visited));
            Assert.That(live.VisitStateOf(139), Is.EqualTo(RoomVisitState.Unrecorded));
            Assert.That(live.IsRefused(104), Is.True);
            Assert.That(live.RefusalOf(104), Does.Contain("refused in test"));
            Assert.That(AirshipDestinationTable.HasRegionUnlock("baaj", live.AirshipDestinations), Is.True);
            Assert.That(AirshipDestinationTable.HasRegionUnlock("omega", live.AirshipDestinations), Is.False);

            // Exit lock states at story = 118:
            // 70->17 Always => Open; 70->139 needs 200..299 => Locked; 70->104 needs >=400 (partial) => Locked; 17->70 Unknown => Unknown.
            Assert.That(live.EvaluateExit(reloaded, 70, 17), Is.EqualTo(ExitLockState.Open));
            Assert.That(live.EvaluateExit(reloaded, 70, 139), Is.EqualTo(ExitLockState.Locked));
            Assert.That(live.EvaluateExit(reloaded, 70, 104), Is.EqualTo(ExitLockState.Locked));
            Assert.That(live.EvaluateExit(reloaded, 17, 70), Is.EqualTo(ExitLockState.Unknown));
            Assert.That(reloaded.GetExitCondition(70, 139).Describe(118), Does.Contain("Locked").And.Contain("200..299"));

            // Advance story to 250: 70->139 becomes Open, 70->104 stays Locked.
            live.NoteLiveWorld(70, 250);
            Assert.That(live.EvaluateExit(reloaded, 70, 139), Is.EqualTo(ExitLockState.Open));
            Assert.That(live.EvaluateExit(reloaded, 70, 104), Is.EqualTo(ExitLockState.Locked));

            // Advance story to 450: 70->139 locks again (>299), 70->104 becomes Unknown (story OK, non-story flag unknown).
            live.NoteLiveWorld(70, 450);
            Assert.That(live.EvaluateExit(reloaded, 70, 139), Is.EqualTo(ExitLockState.Locked));
            Assert.That(live.EvaluateExit(reloaded, 70, 104), Is.EqualTo(ExitLockState.Unknown));
        }

        [Test]
        public void ViewDefaultsTo3DAndSwitchingTo2DPreservesSelectionAndOpenCard()
        {
            _host = new GameObject("room-graph 3d toggle test");
            var view = _host.AddComponent<RoomGraphView>();
            var root = new VisualElement();
            Assert.That(view.Build(root), Is.True);

            var model = MakeSampleModel("toggle-key");
            view.OpenForTest(model, currentMap: 70, storyProgress: 118);

            // 3D is the default view.
            Assert.That(view.Is3DMode, Is.True);
            Assert.That(view.Layout3D, Is.Not.Null);
            Assert.That(view.CursorMap, Is.EqualTo(70));

            // Pin details card on room 20, then switch to 2D and back to 3D: selection and card must persist.
            view.SelectRoom(20);
            Assert.That(view.SelectedMap, Is.EqualTo(20));
            Assert.That(view.DetailsCardVisible, Is.True);

            view.ToggleViewMode();
            Assert.That(view.Is3DMode, Is.False);
            Assert.That(view.SelectedMap, Is.EqualTo(20), "switching to 2D keeps selected room");
            Assert.That(view.CursorMap, Is.EqualTo(20), "switching to 2D keeps cursor room");
            Assert.That(view.DetailsCardVisible, Is.True, "switching to 2D keeps details card open");

            view.ToggleViewMode();
            Assert.That(view.Is3DMode, Is.True);
            Assert.That(view.SelectedMap, Is.EqualTo(20), "switching back to 3D keeps selected room");
            Assert.That(view.DetailsCardVisible, Is.True, "switching back to 3D keeps details card open");
            Assert.That(view.IsCanvasDirtyForTest, Is.True, "switching 2D -> 3D must repaint canvas to clear 2D vector mesh");

            view.Close();
            Assert.That(view.IsOpen, Is.False);
        }

        [Test]
        public void Scene3DMeshesHaveOutwardAndUpwardWinding()
        {
            var rooms = new[]
            {
                new RoomNode(104, "luca0100", "/map/luca/luca01/", "luca", "Luca - Square", "luca"),
                new RoomNode(120, "mihn0000", "/map/mihn/mihn00/", "mihn", "Mi'ihen Highroad", "miihen"),
                new RoomNode(194, "hiku0000", "/map/hiku/hiku00/", "hiku", "Airship - Bridge", "airship"),
            };
            var exits = new Dictionary<int, IReadOnlyList<int>>
            {
                { 104, new[] { 120 } }, // one-way -> tests 3D arrow cone too
                { 120, Array.Empty<int>() },
                { 194, Array.Empty<int>() },
            };
            var model = RoomGraphData.BuildModel("winding-key", "us", rooms, exits);
            var layout2D = RoomGraphLayout.Compute(model);
            var layout3D = RoomGraphLayout3D.Compute(model, layout2D);
            var live = new RoomGraphLiveState();
            live.NoteLiveWorld(104, 100);

            using var scene = new RoomGraphScene3D();
            scene.RebuildStaticTerrain(layout3D);
            scene.RebuildDynamicGraph(model, layout3D, live, hoveredMap: -1, selectedMap: 104, cursorMap: 104);

            AssertMeshWindingMatchesNormals(scene.TerrainMesh, "Spira Terrain", requireUpwardTopFaces: true);
            AssertMeshWindingMatchesNormals(scene.NodesOpaqueMesh, "Nodes & Links", requireUpwardTopFaces: false);
        }

        private static void AssertMeshWindingMatchesNormals(Mesh? mesh, string label, bool requireUpwardTopFaces)
        {
            Assert.That(mesh, Is.Not.Null, $"{label} mesh created");
            var verts = mesh!.vertices;
            var norms = mesh.normals;
            var tris = mesh.triangles;
            Assert.That(tris.Length, Is.GreaterThan(0), $"{label} has triangles");

            int checkedTris = 0;
            int upwardTops = 0;
            for (int t = 0; t + 2 < tris.Length; t += 3)
            {
                Vector3 a = verts[tris[t]];
                Vector3 b = verts[tris[t + 1]];
                Vector3 c = verts[tris[t + 2]];
                Vector3 geo = Vector3.Cross(b - a, c - a);
                if (geo.sqrMagnitude < 1e-10f) continue;
                geo.Normalize();
                Vector3 avgNorm = (norms[tris[t]] + norms[tris[t + 1]] + norms[tris[t + 2]]).normalized;
                Assert.That(Vector3.Dot(geo, avgNorm), Is.GreaterThan(0.5f),
                    $"{label} triangle {t / 3} winding opposes vertex normal (back-face culled)");
                if (Mathf.Abs(a.y - b.y) < 1e-3f && Mathf.Abs(a.y - c.y) < 1e-3f && a.y > 0.02f)
                {
                    Assert.That(geo.y, Is.GreaterThan(0.9f),
                        $"{label} horizontal top triangle {t / 3} at y={a.y:F2} must face +Y (got {geo.y:F2})");
                    upwardTops++;
                }
                checkedTris++;
            }
            Assert.That(checkedTris, Is.GreaterThan(0));
            if (requireUpwardTopFaces)
                Assert.That(upwardTops, Is.GreaterThan(0), $"{label} must have upward-facing plateau/bridge top triangles");
        }

        // ---- 9. Map-viewer mouse bindings, orbit directions, ground-pinned pan & zoom (lane B147) -----------------------

        [Test]
        public void Mouse3DLeftDragPansGroundRightDragOrbitsWheelZoomsTowardPointerAndClickSelects()
        {
            _host = new GameObject("room-graph mouse 3d test");
            var view = _host.AddComponent<RoomGraphView>();
            var root = new VisualElement();
            Assert.That(view.Build(root), Is.True);

            var model = MakeSampleModel("mouse-3d-key");
            view.OpenForTest(model, currentMap: 70, is3D: true);
            view.FitAll(immediate: true);
            Assert.That(view.Is3DMode, Is.True);
            Assert.That(view.SelectedMap, Is.EqualTo(-1));

            Vector2 canvasSize = new Vector2(1280f, 674f);
            var cam = view.OrbitCamera;

            // 1. Left-drag in 3D pans on the ground plane and pins the ground point under the pointer.
            Vector2 panStart = new Vector2(520f, 360f);
            Vector2 panMid = new Vector2(523f, 360f); // within DragThresholdPx (5 px)
            Vector2 panEnd = new Vector2(680f, 430f); // drag right (+X) and down (+Y)
            Assert.That(cam.TryIntersectDesiredGroundPlane(panStart, canvasSize, out Vector3 grabbedGround), Is.True);
            Vector3 targetBeforePan = cam.DesiredTarget;
            float yawBeforePan = cam.DesiredYawDeg;
            float pitchBeforePan = cam.DesiredPitchDeg;

            Assert.That(view.HandleCanvasPointerDown(button: 0, panStart, pointerId: 1), Is.True);
            Assert.That(view.HandleCanvasPointerMove(panMid, pointerId: 1), Is.True);
            Assert.That(cam.DesiredTarget, Is.EqualTo(targetBeforePan), "below drag threshold does not pan yet");
            Assert.That(view.HandleCanvasPointerMove(panEnd, pointerId: 1), Is.True);
            Assert.That(view.HandleCanvasPointerUp(button: 0, panEnd, pointerId: 1), Is.True);

            // At yaw = 0 (camera south looking north): dragging right shifts target west (-X), dragging down shifts target north (+Z).
            Assert.That(cam.DesiredTarget.x, Is.LessThan(targetBeforePan.x - 1f), "left-drag right moves target west so world moves right");
            Assert.That(cam.DesiredTarget.z, Is.GreaterThan(targetBeforePan.z + 1f), "left-drag down moves target north so world moves down");
            Assert.That(cam.DesiredYawDeg, Is.EqualTo(yawBeforePan).Within(1e-4f), "left-drag does not change yaw");
            Assert.That(cam.DesiredPitchDeg, Is.EqualTo(pitchBeforePan).Within(1e-4f), "left-drag does not change pitch");
            Assert.That(view.SelectedMap, Is.EqualTo(-1), "dragging does not select a room on pointer up");

            cam.SnapImmediate();
            Assert.That(cam.WorldToCanvas(grabbedGround, canvasSize, out Vector2 projectedAfterPan, out _), Is.True);
            Assert.That(Vector2.Distance(projectedAfterPan, panEnd), Is.LessThan(0.5f),
                "ground point grabbed at drag start stays pinned under the pointer");

            // 2. Middle-drag (button 2) also pans on the ground plane in 3D.
            Vector3 targetBeforeMid = cam.DesiredTarget;
            Assert.That(view.HandleCanvasPointerDown(button: 2, new Vector2(640f, 340f), pointerId: 2), Is.True);
            Assert.That(view.HandleCanvasPointerMove(new Vector2(740f, 340f), pointerId: 2), Is.True);
            Assert.That(view.HandleCanvasPointerUp(button: 2, new Vector2(740f, 340f), pointerId: 2), Is.True);
            Assert.That(cam.DesiredTarget.x, Is.LessThan(targetBeforeMid.x - 1f), "middle-drag right pans target west");

            // 3. Right-drag (button 1) orbits with map-viewer "grab the world" directions without moving target.
            cam.SnapImmediate();
            Vector3 targetBeforeOrbit = cam.DesiredTarget;
            float yawBeforeOrbit = cam.DesiredYawDeg;
            float pitchBeforeOrbit = cam.DesiredPitchDeg;

            // Drag right (+X) => camera goes left around target (negative deltaYaw); world turns right under pointer.
            // Drag up (-Y in canvas coords) => camera rises and looks more downward (positive deltaPitch).
            Assert.That(view.HandleCanvasPointerDown(button: 1, new Vector2(640f, 340f), pointerId: 3), Is.True);
            Assert.That(view.HandleCanvasPointerMove(new Vector2(740f, 290f), pointerId: 3), Is.True);
            Assert.That(view.HandleCanvasPointerUp(button: 1, new Vector2(740f, 290f), pointerId: 3), Is.True);

            Assert.That(cam.DesiredTarget, Is.EqualTo(targetBeforeOrbit), "right-drag orbit does not pan target");
            Assert.That(cam.DesiredYawDeg, Is.LessThan(yawBeforeOrbit - 10f), "right-drag right turns world right (camera orbits left => negative yaw)");
            Assert.That(cam.DesiredPitchDeg, Is.GreaterThan(pitchBeforeOrbit + 5f), "right-drag up looks more downward (positive pitch)");
            Assert.That(view.SelectedMap, Is.EqualTo(-1), "right-drag does not select a room");

            // Drag down (+Y in canvas coords) => camera lowers toward horizon (negative deltaPitch).
            float pitchBeforeDown = cam.DesiredPitchDeg;
            Assert.That(view.HandleCanvasPointerDown(button: 1, new Vector2(640f, 340f), pointerId: 4), Is.True);
            Assert.That(view.HandleCanvasPointerMove(new Vector2(640f, 420f), pointerId: 4), Is.True);
            Assert.That(view.HandleCanvasPointerUp(button: 1, new Vector2(640f, 420f), pointerId: 4), Is.True);
            Assert.That(cam.DesiredPitchDeg, Is.LessThan(pitchBeforeDown - 5f), "right-drag down lowers pitch toward horizon");

            // Right-click without drag does not select a room.
            cam.FocusRoom(view.Layout3D.Positions[70], RoomGraphOrbitCamera.DefaultRoomDistance, immediate: true);
            Assert.That(cam.WorldToCanvas(view.Layout3D.Positions[70], canvasSize, out Vector2 room70Pos, out _), Is.True);
            Assert.That(view.HandleCanvasPointerDown(button: 1, room70Pos, pointerId: 5), Is.True);
            Assert.That(view.HandleCanvasPointerUp(button: 1, room70Pos, pointerId: 5), Is.True);
            Assert.That(view.SelectedMap, Is.EqualTo(-1), "right-click without drag does not select room");

            // 4. Left-click without drag (including sub-threshold jitter) selects the room under the pointer.
            Assert.That(view.HandleCanvasPointerDown(button: 0, room70Pos, pointerId: 6), Is.True);
            Assert.That(view.HandleCanvasPointerMove(room70Pos + new Vector2(2f, -1f), pointerId: 6), Is.True);
            Assert.That(view.HandleCanvasPointerUp(button: 0, room70Pos + new Vector2(2f, -1f), pointerId: 6), Is.True);
            Assert.That(view.SelectedMap, Is.EqualTo(70), "left-click without drag selects room under pointer");
            Assert.That(view.DetailsCardVisible, Is.True);

            // 5. Mouse wheel zoom in 3D zooms toward the pointer, keeping the ground point under the pointer pinned.
            view.FitAll(immediate: true);
            Vector2 zoomPointer = new Vector2(920f, 260f);
            Assert.That(cam.TryIntersectDesiredGroundPlane(zoomPointer, canvasSize, out Vector3 groundUnderPointer), Is.True);
            float distBeforeZoom = cam.DesiredDistance;
            view.ZoomAt(zoomPointer, 1.4f);
            cam.SnapImmediate();
            Assert.That(cam.Distance, Is.LessThan(distBeforeZoom), "wheel zoom in reduces orbit distance");
            Assert.That(cam.WorldToCanvas(groundUnderPointer, canvasSize, out Vector2 projectedAfterZoom, out _), Is.True);
            Assert.That(Vector2.Distance(projectedAfterZoom, zoomPointer), Is.LessThan(0.5f),
                "3D wheel zoom keeps ground point under pointer pinned");
        }

        [Test]
        public void KeyboardAndPadOrbitMatchMouseGrabWorldConventionAnd2DRightDragIsHarmless()
        {
            _host = new GameObject("room-graph orbit sense + 2d test");
            var view = _host.AddComponent<RoomGraphView>();
            var root = new VisualElement();
            Assert.That(view.Build(root), Is.True);

            var model = MakeSampleModel("orbit-sense-key");
            view.OpenForTest(model, currentMap: 70, is3D: true);
            view.FitAll(immediate: true);
            var cam = view.OrbitCamera;

            // Keyboard E (+1) turns world right (camera goes left => negative yaw), matching mouse right-drag right.
            float yaw0 = cam.DesiredYawDeg;
            view.ApplyKeyboardOrbit3D(rightMinusLeft: 1f, dt: 0.1f);
            Assert.That(cam.DesiredYawDeg, Is.LessThan(yaw0 - 1f), "E key orbits camera left (negative yaw) matching mouse drag right");

            // Keyboard Q (-1) turns world left (camera goes right => positive yaw).
            float yaw1 = cam.DesiredYawDeg;
            view.ApplyKeyboardOrbit3D(rightMinusLeft: -1f, dt: 0.2f);
            Assert.That(cam.DesiredYawDeg, Is.GreaterThan(yaw1 + 1f), "Q key orbits camera right (positive yaw) matching mouse drag left");

            // Pad right stick right (+X) => negative yaw; right stick up (+Y) => positive pitch (camera looks more downward).
            float yaw2 = cam.DesiredYawDeg;
            float pitch2 = cam.DesiredPitchDeg;
            view.ApplyRightStickOrbit3D(new Vector2(1f, 0.8f), dt: 0.1f);
            Assert.That(cam.DesiredYawDeg, Is.LessThan(yaw2 - 1f), "pad right-stick right gives negative yaw matching mouse drag right");
            Assert.That(cam.DesiredPitchDeg, Is.GreaterThan(pitch2 + 1f), "pad right-stick up gives positive pitch matching mouse drag up");

            // Switch to 2D: left-drag pans, click selects, right-drag is ignored harmlessly.
            view.SetViewMode(is3D: false, immediate: true);
            Assert.That(view.Is3DMode, Is.False);
            Vector2 panBefore = view.Pan;
            Assert.That(view.HandleCanvasPointerDown(button: 1, new Vector2(640f, 340f), pointerId: 10), Is.False,
                "right-down in 2D is ignored");
            Assert.That(view.HandleCanvasPointerMove(new Vector2(760f, 420f), pointerId: 10), Is.False);
            Assert.That(view.HandleCanvasPointerUp(button: 1, new Vector2(760f, 420f), pointerId: 10), Is.False);
            Assert.That(view.Pan, Is.EqualTo(panBefore), "right-drag in 2D does not move pan");
            Assert.That(view.SelectedMap, Is.EqualTo(-1), "right-drag in 2D does not select");

            // Left-drag in 2D still pans (dragging right moves pan left so world moves right).
            Assert.That(view.HandleCanvasPointerDown(button: 0, new Vector2(640f, 340f), pointerId: 11), Is.True);
            Assert.That(view.HandleCanvasPointerMove(new Vector2(740f, 340f), pointerId: 11), Is.True);
            Assert.That(view.HandleCanvasPointerUp(button: 0, new Vector2(740f, 340f), pointerId: 11), Is.True);
            Assert.That(view.Pan.x, Is.LessThan(panBefore.x - 10f), "left-drag right in 2D pans world right");
        }

        [Test]
        public void Mouse3DPanKeepsGrabbedPointUnderPointerWhileDraggingWithoutWaitingForSmoothing()
        {
            _host = new GameObject("room-graph pan follow test");
            var view = _host.AddComponent<RoomGraphView>();
            Assert.That(view.Build(new VisualElement()), Is.True);
            view.OpenForTest(MakeSampleModel("pan-follow-key"), currentMap: 70, is3D: true);
            view.FitAll(immediate: true);
            var cam = view.OrbitCamera;
            Vector2 canvasSize = new Vector2(1280f, 674f);

            Vector2 start = new Vector2(600f, 380f);
            Assert.That(cam.TryIntersectDesiredGroundPlane(start, canvasSize, out Vector3 grabbed), Is.True);
            Assert.That(view.HandleCanvasPointerDown(button: 0, start, pointerId: 1), Is.True);
            // Several moves in one drag, with no smoothing Tick and no SnapImmediate in between: the drawn
            // camera (Target/Position) must keep the grabbed ground point under the pointer at every step.
            Vector2[] path = { new Vector2(640f, 390f), new Vector2(700f, 420f), new Vector2(760f, 400f) };
            foreach (Vector2 p in path)
            {
                Assert.That(view.HandleCanvasPointerMove(p, pointerId: 1), Is.True);
                Assert.That(cam.WorldToCanvas(grabbed, canvasSize, out Vector2 drawn, out _), Is.True);
                Assert.That(Vector2.Distance(drawn, p), Is.LessThan(0.5f),
                    $"grabbed point drawn at {drawn}, pointer at {p}: the pan must not trail behind the pointer");
            }
            Assert.That(view.HandleCanvasPointerUp(button: 0, path[path.Length - 1], pointerId: 1), Is.True);

            // A long drag toward the edge stays inside the graph's bounds for both the desired and drawn target.
            for (int i = 0; i < 40; i++)
            {
                Assert.That(view.HandleCanvasPointerDown(button: 0, new Vector2(100f, 300f), pointerId: 2), Is.True);
                view.HandleCanvasPointerMove(new Vector2(1180f, 300f), pointerId: 2);
                view.HandleCanvasPointerUp(button: 0, new Vector2(1180f, 300f), pointerId: 2);
            }
            Bounds b = view.Layout3D!.WorldBounds;
            Assert.That(cam.Target.x, Is.InRange(b.min.x - 18.01f, b.max.x + 18.01f), "drawn target clamped like the desired one");
            Assert.That(cam.DesiredTarget.x, Is.InRange(b.min.x - 18.01f, b.max.x + 18.01f));
            Assert.That(float.IsNaN(cam.Target.x) || float.IsNaN(cam.Target.z), Is.False);
        }

        [Test]
        public void CanvasDragEndsWhenTheReleaseIsLost()
        {
            _host = new GameObject("room-graph lost release test");
            var view = _host.AddComponent<RoomGraphView>();
            Assert.That(view.Build(new VisualElement()), Is.True);
            view.OpenForTest(MakeSampleModel("lost-release-key"), currentMap: 70, is3D: true);
            view.FitAll(immediate: true);
            var cam = view.OrbitCamera;

            Assert.That(view.HandleCanvasPointerDown(button: 0, new Vector2(600f, 380f), pointerId: 1), Is.True);
            Assert.That(view.HandleCanvasPointerMove(new Vector2(700f, 380f), pointerId: 1, pressedButtons: 1), Is.True);
            // The button came up outside the window (no PointerUp): the next plain move must not pan.
            Vector3 targetAfterDrag = cam.DesiredTarget;
            Assert.That(view.HandleCanvasPointerMove(new Vector2(900f, 200f), pointerId: 1, pressedButtons: 0), Is.False,
                "a move with no button held ends the drag and is treated as hover");
            Assert.That(cam.DesiredTarget, Is.EqualTo(targetAfterDrag), "hover after a lost release does not pan");
            Assert.That(view.HandleCanvasPointerUp(button: 0, new Vector2(900f, 200f), pointerId: 1), Is.False,
                "a late release after the drag ended is ignored");

            // Right-drag orbit cancelled the same way (capture lost) leaves yaw alone on later moves.
            Assert.That(view.HandleCanvasPointerDown(button: 1, new Vector2(600f, 380f), pointerId: 2), Is.True);
            view.CancelCanvasDrag();
            float yaw = cam.DesiredYawDeg;
            Assert.That(view.HandleCanvasPointerMove(new Vector2(800f, 380f), pointerId: 2, pressedButtons: 0), Is.False);
            Assert.That(cam.DesiredYawDeg, Is.EqualTo(yaw), "no orbit after the drag was cancelled");
            Assert.That(view.SelectedMap, Is.EqualTo(-1), "a cancelled drag never selects");
        }

        // ---- Helpers ----------------------------------------------------------------------------------------------------

        private static RoomEdge? FindEdge(IReadOnlyList<RoomEdge> edges, int a, int b)
        {
            foreach (var e in edges)
                if ((e.From == a && e.To == b) || (e.TwoWay && e.From == b && e.To == a)) return e;
            return null;
        }

        private static RoomGraphModel MakeSampleModel(string key)
        {
            var rooms = new[]
            {
                new RoomNode(70, "bsil0000", "/map/bsil/bsil00/", "bsil", "Besaid - Beach", "besaid"),
                new RoomNode(20, "bsil0200", "/map/bsil/bsil02/", "bsil", "Besaid - Valley", "besaid"),
                new RoomNode(21, "bsil0300", "/map/bsil/bsil03/", "bsil", "Besaid - Promontory", "besaid"),
                new RoomNode(22, "bsvr0000", "/map/bsvr/bsvr00/", "bsvr", "Besaid Village", "besaid"),
                new RoomNode(19, "bsil0100", "/map/bsil/bsil01/", "bsil", "Besaid - Port", "besaid"),
                new RoomNode(43, "slik0000", "/map/slik/slik00/", "slik", "S.S. Liki - Deck", "ss-liki"),
                new RoomNode(44, "slik0100", "/map/slik/slik01/", "slik", "S.S. Liki - Cabin", "ss-liki"),
                new RoomNode(45, "ptkl0000", "/map/ptkl/ptkl00/", "ptkl", "Kilika - Port", "kilika"),
                new RoomNode(46, "klyt0000", "/map/klyt/klyt00/", "klyt", "Kilika Woods", "kilika"),
                new RoomNode(77, "luca0000", "/map/luca/luca00/", "luca", "Luca - Square", "luca"),
            };
            var exits = new Dictionary<int, IReadOnlyList<int>>
            {
                { 70, new[] { 20, 19, 999 } },
                { 20, new[] { 70, 21 } },
                { 21, new[] { 20, 22 } },
                { 22, new[] { 21 } },
                { 19, new[] { 70, 43 } },
                { 43, new[] { 44, 45 } },
                { 44, new[] { 43 } },
                { 45, new[] { 46 } },
                { 46, new[] { 45, 77 } },
                { 77, Array.Empty<int>() },
            };
            return RoomGraphData.BuildModel(key, "us", rooms, exits);
        }
    }
}
