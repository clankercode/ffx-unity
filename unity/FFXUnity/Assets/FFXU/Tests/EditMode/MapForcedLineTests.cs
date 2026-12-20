#nullable enable
using System;
using FFXU.Api;
using FFXU.Interop;
using FFXU.Runtime;
using FFXU.Runtime.Allocation;
using FFXU.Runtime.RoomMap;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests.EditMode
{
    /// <summary>
    /// Lane B579 (sin-forced-paths): the map's one-way arrows, for the event lines a room's script lets the player cross
    /// one way only. Synthetic rooms throughout: the native reader's verdicts are rows the tests inject, so no game has
    /// to run (only the view's own tests need the editor, as every view test does).
    /// </summary>
    public sealed class MapForcedLineTests
    {
        // Two ramps side by side (field space, y down): the west one climbs towards +z, the east one towards -z, with no
        // floor between them. Three event lines lie across them (worker 12 is a story line: the reader gives it no row),
        // a fourth line is an exit, and a box trigger is no line at all.
        private const string Room = @"{
          ""level"": ""/map/test/test00/"", ""key"": ""test00"",
          ""events"": [
            {""name"": ""test0000"", ""map"": 70, ""mapFile"": ""a/mapout.vpa"", ""script"": {
              ""entrances"": [{""index"": 0, ""position"": [100, -50, 100], ""yaw"": 0}],
              ""workers"": [
                {""index"": 10, ""type"": 2, ""line"": [[20, -50, 100], [180, -50, 100]]},
                {""index"": 11, ""type"": 2, ""line"": [[320, -50, 100], [480, -50, 100]]},
                {""index"": 12, ""type"": 2, ""line"": [[20, -75, 150], [180, -75, 150]]},
                {""index"": 13, ""type"": 2, ""line"": [[0, 0, 0], [200, 0, 0]], ""exits"": [{""map"": 71, ""entrance"": 0, ""entry"": 2}]},
                {""index"": 14, ""type"": 3, ""box"": [5, 5, null], ""point"": [50, -4, 0]}
              ]}},
            {""name"": ""test0001"", ""map"": 71, ""mapFile"": ""a/mapout.vpa"", ""script"": {""entrances"": [], ""workers"": []}}
          ],
          ""mapFiles"": {""a/mapout.vpa"": {""sections"": [], ""cameras"": [], ""walkMeshes"": [
            {""page"": 0, ""version"": 4611, ""scale"": 10,
             ""vertices"": [0,0,0, 200,0,0, 200,-100,200, 0,-100,200,  300,-100,0, 500,-100,0, 500,0,200, 300,0,200],
             ""triangles"": [0,1,2, -1,-1,1, 0,  0,2,3, 0,-1,-1, 0,  4,5,6, -1,-1,1, 0,  4,6,7, 0,-1,-1, 0]}
          ]}}
        }";
        private const string Ramps = "0,0,0, 200,0,0, 200,-100,200, 0,-100,200,  300,-100,0, 500,-100,0, 500,0,200, 300,0,200";
        private const string WestLine = "[[20, -50, 100], [180, -50, 100]]";

        // A flat floor whose edge runs a little aslant, and a bank rising from it towards +z (one unit up for one along).
        // The line lies along the floor, its middle well clear of the bank and its east end on the bank's foot.
        private const string BankRoom = @"{
          ""level"": ""/map/test/test00/"", ""key"": ""test00"",
          ""events"": [
            {""name"": ""test0000"", ""map"": 70, ""mapFile"": ""a/mapout.vpa"", ""script"": {
              ""entrances"": [], ""workers"": [
                {""index"": 10, ""type"": 2, ""line"": [[20, 0, 16], [180, 0, 16]]}
              ]}}
          ],
          ""mapFiles"": {""a/mapout.vpa"": {""sections"": [], ""cameras"": [], ""walkMeshes"": [
            {""page"": 0, ""version"": 4611, ""scale"": 10,
             ""vertices"": [-50,0,50.5, 250,0,5.5, 250,0,-200, -50,0,-200,  -50,-100,150.5, 250,-100,105.5],
             ""triangles"": [0,1,2, -1,-1,1, 0,  0,2,3, 0,-1,-1, 0,  0,4,5, -1,-1,1, 0,  0,5,1, 0,-1,-1, 0]}
          ]}}
        }";

        // A level floor with one event line on it: the walk mesh alone cannot say which way the line lets the player pass.
        private const string FlatRoom = @"{
          ""level"": ""/map/test/test00/"", ""key"": ""test00"",
          ""events"": [
            {""name"": ""test0000"", ""map"": 70, ""mapFile"": ""a/mapout.vpa"", ""script"": {
              ""entrances"": [], ""workers"": [
                {""index"": 10, ""type"": 2, ""line"": [[20, 0, 16], [180, 0, 16]]}
              ]}}
          ],
          ""mapFiles"": {""a/mapout.vpa"": {""sections"": [], ""cameras"": [], ""walkMeshes"": [
            {""page"": 0, ""version"": 4611, ""scale"": 10,
             ""vertices"": [-50,0,50.5, 250,0,5.5, 250,0,-200, -50,0,-200],
             ""triangles"": [0,1,2, -1,-1,1, 0,  0,2,3, 0,-1,-1, 0]}
          ]}}
        }";

        private static MapData Data(string json = Room, int map = 70) => MapData.Parse(json, map)!;

        private static void Near(Vector3 expected, Vector3 actual, string? because = null) =>
            Assert.That(Vector3.Distance(expected, actual), Is.LessThan(1e-3f), because ?? $"expected {expected:F2}, got {actual:F2}");

        /// <summary>The reader's row for one line: worker, direction, and no named carry place.</summary>
        private static MapForcedLine[] Resolve(MapData data, int worker, int direction) =>
            MapForcedLines.Resolve(data.EventLines, data.Walk, new[] { worker, direction, 0, 0 }, 1);

        // ---- the room's data --------------------------------------------------------------------------------------

        [Test]
        public void EventLineTriggersAreReadWithTheirWorkerAndBothEnds()
        {
            var data = Data();
            Assert.That(data.EventLines.Length, Is.EqualTo(3), "the three lines that are no exit; the box trigger is no line");
            Assert.That(data.Exits.Length, Is.EqualTo(1), "the line with exits is still an exit");
            for (int i = 0; i < data.EventLines.Length; i++) Assert.That(data.EventLines[i].Worker, Is.EqualTo(10 + i), "in the script's order");
            // field y points down: (x, y, z) is (x, -y, z) in Unity
            Near(new Vector3(20, 50, 100), data.EventLines[0].A);
            Near(new Vector3(180, 50, 100), data.EventLines[0].B);
            Near(new Vector3(100, 50, 100), data.EventLines[0].Middle);
            Near(Vector3.forward, data.EventLines[0].Normal);
            Assert.That(data.EventLines[0].IsLine, Is.True);
        }

        // ---- the arrows -------------------------------------------------------------------------------------------

        [Test]
        public void AForcedLineGivesOneArrowAtItsMiddleAndTheOthersNone()
        {
            var data = Data();
            // the reader decided workers 10 (a drop) and 11 (a climb); 12 is a story line and gets no row
            var arrows = MapForcedLines.Resolve(data.EventLines, data.Walk,
                new[] { 10, MapForcedLines.Down, 0, 0, 11, MapForcedLines.Up, 0, 0 }, 2);
            Assert.That(arrows.Length, Is.EqualTo(2), "two arrows: none for the story line, none for the exit");
            Assert.That(arrows[0].Worker, Is.EqualTo(10));
            Near(new Vector3(100, 50, 100), arrows[0].Position);
            Assert.That(arrows[0].Direction, Is.EqualTo(MapForcedLines.Down));
            Assert.That(arrows[1].Worker, Is.EqualTo(11));
            Near(new Vector3(400, 50, 100), arrows[1].Position);
            Assert.That(arrows[1].Direction, Is.EqualTo(MapForcedLines.Up));
        }

        [Test]
        public void UpPointsAtTheHigherFloorAndDownAtTheLowerOne()
        {
            var data = Data();
            // the west ramp climbs towards +z, the east one towards -z
            Near(Vector3.forward, Resolve(data, 10, MapForcedLines.Up)[0].Allowed);
            Near(Vector3.back, Resolve(data, 10, MapForcedLines.Down)[0].Allowed);
            Near(Vector3.back, Resolve(data, 11, MapForcedLines.Up)[0].Allowed);
            Near(Vector3.forward, Resolve(data, 11, MapForcedLines.Down)[0].Allowed);
            // the arrow stands on the ground and faces the way the player may go
            foreach (var direction in new[] { MapForcedLines.Up, MapForcedLines.Down })
            {
                var arrow = Resolve(data, 10, direction)[0];
                Assert.That(arrow.Allowed.y, Is.EqualTo(0).Within(1e-5f));
                Assert.That(arrow.Allowed.magnitude, Is.EqualTo(1).Within(1e-4f));
                Near(arrow.Allowed, MapMarkers.Facing(arrow.Marker.Facing));
            }
        }

        [Test]
        public void ARoomWithoutEventLinesGetsNoArrowFromAnyRow()
        {
            var data = Data(Room, 71);
            Assert.That(data.EventLines, Is.Empty);
            Assert.That(data.Walk, Is.Not.Null, "the room shares the level's floor");
            Assert.That(MapForcedLines.Resolve(data.EventLines, data.Walk, new[] { 10, 2, 0, 0, 0, 1, 0, 0 }, 2), Is.Empty);
            // nor without a floor to ask
            Assert.That(MapForcedLines.Resolve(Data().EventLines, null, new[] { 10, 2, 0, 0 }, 1), Is.Empty);
            Assert.That(MapForcedLines.Resolve(null, Data().Walk, new[] { 10, 2, 0, 0 }, 1), Is.Empty);
        }

        [Test]
        public void ARowForAWorkerThatIsNoEventLineOfTheRoomIsIgnored()
        {
            var data = Data();
            // 13 is the exit's line, 14 the box trigger and 99 no worker of this script; a row needs a direction the map knows
            var arrows = MapForcedLines.Resolve(data.EventLines, data.Walk,
                new[] { 13, 1, 0, 0, 14, 2, 0, 0, 99, 1, 0, 0, 10, 0, 0, 0, 10, 3, 0, 0, -1, 1, 0, 0 }, 6);
            Assert.That(arrows, Is.Empty);
            // beside a decided row such rows add nothing
            var two = MapForcedLines.Resolve(data.EventLines, data.Walk, new[] { 13, 1, 0, 0, 10, 2, 0, 0, 99, 2, 0, 0, 14, 1, 0, 0 }, 4);
            Assert.That(two.Length, Is.EqualTo(1));
            Assert.That(two[0].Worker, Is.EqualTo(10));
        }

        [Test]
        public void FlatGroundAcrossTheLineGivesNoArrow()
        {
            var data = Data(Room.Replace(Ramps, "0,-50,0, 200,-50,0, 200,-50,200, 0,-50,200,  300,-50,0, 500,-50,0, 500,-50,200, 300,-50,200"));
            Assert.That(Resolve(data, 10, MapForcedLines.Up), Is.Empty, "no side is higher: nothing is guessed");
        }

        [Test]
        public void AFloorThatIsNearlyFlatAcrossTheLineGivesNoArrow()
        {
            // the ramps above climb 12 units over the probe's 24; one that climbs 1.2 units over 200 is flat to the map
            var data = Data(Room.Replace(Ramps, "0,-50,0, 200,-50,0, 200,-51.2,200, 0,-51.2,200,  300,-51.2,0, 500,-51.2,0, 500,-50,200, 300,-50,200"));
            Assert.That(Resolve(data, 10, MapForcedLines.Up), Is.Empty);
            Assert.That(Resolve(data, 10, MapForcedLines.Down), Is.Empty);
        }

        [Test]
        public void ALineWithNoFloorWithinTheProbeOnASideGivesNoArrow()
        {
            // the line lies 4 units from the ramp's foot: the probe towards -z is off the floor
            var data = Data(Room.Replace(WestLine, "[[20, -2, 4], [180, -2, 4]]"));
            Assert.That(Resolve(data, 10, MapForcedLines.Up), Is.Empty);
            Assert.That(Resolve(data, 10, MapForcedLines.Down), Is.Empty);
        }

        [Test]
        public void ALevelLineWhoseRowNamesTheCarrysPlacePointsThere()
        {
            var data = Data(FlatRoom);
            var arrows = MapForcedLines.Resolve(data.EventLines, data.Walk,
                new[] { 10, MapForcedLines.Up, 0, 60_000 }, 1);
            Assert.That(arrows.Length, Is.EqualTo(1), "level across the line: the carry's place says the way");
            var way = FFXU.Runtime.GameStateView.FieldPoint(new Vector3(0, 0, 60)) - FFXU.Runtime.GameStateView.FieldPoint(Vector3.zero);
            way.y = 0;
            Near(way.normalized, arrows[0].Allowed, "towards +z in the field, 60 units from the line's middle");
            Assert.That(arrows[0].Direction, Is.EqualTo(MapForcedLines.Up));
            Near(new Vector3(100, 0, 16), arrows[0].Position);
        }

        [Test]
        public void ALevelLineWithNoNamedCarrysPlaceOrATooNearOneGivesNoArrow()
        {
            var data = Data(FlatRoom);
            var noSide = new System.Collections.Generic.List<int>();
            Assert.That(MapForcedLines.Resolve(data.EventLines, data.Walk, new[] { 10, MapForcedLines.Down, 0, 0 }, 1, noSide), Is.Empty,
                "the script computes the place: no way named");
            Assert.That(MapForcedLines.Resolve(data.EventLines, data.Walk,
                new[] { 10, MapForcedLines.Down, 3_000, -2_000 }, 1, noSide), Is.Empty,
                "a place too near the line's middle says no way");
            Assert.That(noSide, Is.EqualTo(new[] { 10, 10 }));
        }

        [Test]
        public void ALineWithNoLengthOnTheGroundGivesNoArrow()
        {
            var data = Data(Room.Replace(WestLine, "[[100, -50, 100], [100, -50, 100]]"));
            Assert.That(data.EventLines[0].IsLine, Is.False);
            Assert.That(Resolve(data, 10, MapForcedLines.Up), Is.Empty);
        }

        [Test]
        public void TwoRowsForOneLineGiveOneArrow()
        {
            var data = Data();
            var arrows = MapForcedLines.Resolve(data.EventLines, data.Walk, new[] { 10, 2, 0, 0, 10, 1, 0, 0 }, 2);
            Assert.That(arrows.Length, Is.EqualTo(1), "the first row wins");
            Assert.That(arrows[0].Direction, Is.EqualTo(MapForcedLines.Down));
        }

        [Test]
        public void ALineNamedByTwoRowsIsAskedOnce()
        {
            var data = Data(Room.Replace(Ramps, "0,-50,0, 200,-50,0, 200,-50,200, 0,-50,200,  300,-50,0, 500,-50,0, 500,-50,200, 300,-50,200"));
            var noSide = new System.Collections.Generic.List<int>();
            var arrows = MapForcedLines.Resolve(data.EventLines, data.Walk, new[] { 10, 1, 0, 0, 10, 2, 0, 0 }, 2, noSide);
            Assert.That(arrows, Is.Empty, "flat ground: neither row makes an arrow");
            Assert.That(noSide, Is.EqualTo(new[] { 10 }), "said once: the second row names a line asked already");
        }

        [TestCase(-1)]
        [TestCase(0)]
        [TestCase(1)]
        public void CountsTheRowsDoNotHaveGiveNoArrow(int count)
        {
            var data = Data();
            Assert.That(MapForcedLines.Resolve(data.EventLines, data.Walk, null, count), Is.Empty);
            Assert.That(MapForcedLines.Resolve(data.EventLines, data.Walk, new int[0], count), Is.Empty);
            Assert.That(MapForcedLines.Resolve(data.EventLines, data.Walk, new[] { 10 }, count), Is.Empty, "not one whole row");
            Assert.That(MapForcedLines.Resolve(data.EventLines, data.Walk, new[] { 10, 1 }, count), Is.Empty, "not one whole row: none");
            // more rows said than the buffer holds: what is there is used
            Assert.That(MapForcedLines.Resolve(data.EventLines, data.Walk, new[] { 10, 2, 0, 0 }, 99).Length, Is.EqualTo(1));
        }

        [Test]
        public void ALineWhoseMiddleLiesOnFlatGroundIsReadFromThePointsAlongIt()
        {
            var data = Data(BankRoom);
            // the middle's own probes both stand on the flat floor; towards the line's east end they reach the bank
            var up = Resolve(data, 10, MapForcedLines.Up);
            Assert.That(up.Length, Is.EqualTo(1));
            Near(new Vector3(100, 0, 16), up[0].Position);
            Near(Vector3.forward, up[0].Allowed, "the bank is on the +z side: that is the higher floor");
            Near(Vector3.back, Resolve(data, 10, MapForcedLines.Down)[0].Allowed);
        }

        [Test]
        public void PointsAlongTheLineThatDisagreeGiveNoArrow()
        {
            // the west floor climbs towards +z and the east one towards -z, with a gap under the line's middle:
            // four points along the line see one side higher and four the other
            const string twoBanks = @"{
              ""level"": ""/map/test/test00/"", ""key"": ""test00"",
              ""events"": [{""name"": ""test0000"", ""map"": 70, ""mapFile"": ""a/mapout.vpa"", ""script"": {""entrances"": [], ""workers"": [
                {""index"": 10, ""type"": 2, ""line"": [[20, -50, 100], [180, -50, 100]]}
              ]}}],
              ""mapFiles"": {""a/mapout.vpa"": {""sections"": [], ""cameras"": [], ""walkMeshes"": [
                {""page"": 0, ""version"": 4611, ""scale"": 10,
                 ""vertices"": [0,0,0, 90,0,0, 90,-100,200, 0,-100,200,  110,-100,0, 200,-100,0, 200,0,200, 110,0,200],
                 ""triangles"": [0,1,2, -1,-1,1, 0,  0,2,3, 0,-1,-1, 0,  4,5,6, -1,-1,1, 0,  4,6,7, 0,-1,-1, 0]}
              ]}}
            }";
            var data = Data(twoBanks);
            Assert.That(data.Walk!.TriangleCount, Is.EqualTo(4));
            Assert.That(Resolve(data, 10, MapForcedLines.Up), Is.Empty);
        }

        // ---- how it is drawn --------------------------------------------------------------------------------------

        [Test]
        public void TheArrowIsAGroundMarkerThatIsNeverPinnedToTheRim()
        {
            var m = MapMarker.Of(MarkerKind.OneWay, Vector3.zero);
            Assert.That(m.Pinned, Is.False, "a ground feature is not pinned over things beyond the minimap's edge");
            Assert.That(m.Layer, Is.EqualTo(0), "drawn with the exits, under people and the things to walk to");
            Assert.That(m.Icon, Is.EqualTo(MarkerKind.OneWay));
            Assert.That(MapMarkers.Shape(MarkerKind.OneWay), Is.EqualTo(MapMarkers.Shape(MarkerKind.Destination)), "the dart");
            Assert.That(MapMarkers.Colour(MarkerKind.OneWay), Is.Not.EqualTo(MapMarkers.Colour(MarkerKind.Player)), "not the player's gold");
            Assert.That(MapMarkers.Colour(MarkerKind.OneWay), Is.Not.EqualTo(MapMarkers.Colour(MarkerKind.Destination)), "not the objective's red");
            Assert.That(MapMarkers.Radius(MarkerKind.OneWay), Is.InRange(MapMarkers.Radius(MarkerKind.Exit), MapMarkers.Radius(MarkerKind.Destination)), "the size of the other ground markers");
            Assert.That(MapMarkers.Reach(MarkerKind.OneWay), Is.GreaterThanOrEqualTo(1.2f + .26f + .1f), "the dart's point, its outline and its soft edge");
            Assert.That(MapMarkers.IsGround(MarkerKind.OneWay), Is.True, "the player can stand on it, like an exit");
            Assert.That(MapMarkers.IsGround(MarkerKind.Exit), Is.True);
            Assert.That(MapMarkers.IsGround(MarkerKind.Chest), Is.False);
            Assert.That(float.IsNaN(m.Facing), Is.True, "the kind alone has no direction");
        }

        [Test]
        public void TheFogHidesItUntilWalkedNear()
        {
            var bitmap = new byte[MapFog.BitmapBytes];
            var spot = new Vector3(100, 50, 100);
            Assert.That(MapFog.AlwaysVisibleMarker(MarkerKind.OneWay), Is.False, "found with the fog, like a chest");
            Assert.That(MapFog.ShowsMarker(true, bitmap, 0, 0, 40f, MarkerKind.OneWay, spot), Is.False);
            // cell (2, 0): the point lies beyond the grid's origin, which clamps to the first row
            bitmap[2 >> 3] |= (byte)(1 << (2 & 7));
            Assert.That(MapFog.ShowsMarker(true, bitmap, 0, 0, 40f, MarkerKind.OneWay, spot), Is.True);
            Assert.That(MapFog.ShowsMarker(false, bitmap, 0, 0, 40f, MarkerKind.OneWay, spot), Is.True, "no fog in the room");
        }

        [Test]
        public void TheLegendNamesIt()
        {
            int index = Array.IndexOf(MapView.LegendKinds, MarkerKind.OneWay);
            Assert.That(index, Is.GreaterThanOrEqualTo(0));
            Assert.That(MapView.LegendNames[index], Is.EqualTo("One way"));
            Assert.That(MapView.LegendAlways[index], Is.False, "only in a room that has one");
        }

        // ---- the view ---------------------------------------------------------------------------------------------

        // public and non-public, instance and static: MapView.Instance is a public static property with a private setter
        private const System.Reflection.BindingFlags Any = System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic
            | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static;
        /// <summary>The frames one window holds: a small object a frame is many for the collector to count at once.</summary>
        private const int Frames = 4096;
        private GameObject? _go;
        private MapView? _previous;
        private MapView _view = null!;

        private MapView View()
        {
            if (_go != null) return _view;
            _previous = MapView.Instance;
            _go = new GameObject("Map forced line test");
            _view = _go.AddComponent<MapView>();
            return _view;
        }

        [TearDown]
        public void DropView()
        {
            MapView.ForcedLinesReader = null;
            // Awake may have made this the instance, and OnDestroy does not run on every edit-mode teardown
            if (_go != null)
            {
                typeof(MapView).GetProperty("Instance", Any)!.SetValue(null, _previous);
                UnityEngine.Object.DestroyImmediate(_go);
            }
        }

        private static void Set(MapView view, string field, object? value) => typeof(MapView).GetField(field, Any)!.SetValue(view, value);

        /// <summary>The view holds <paramref name="data"/>'s room, read and ready.</summary>
        private static void Show(MapView view, MapData data)
        {
            Set(view, "_level", data.Level);
            Set(view, "_map", data.Map);
            Set(view, "_data", data);
            Set(view, "_roomReady", true);
        }

        [Test]
        public void TheViewDrawsTheArrowsOfTheRoomFromTheRowsItIsGiven()
        {
            var data = Data();
            var view = View();
            Show(view, data);
            Assert.That(view.ApplyForcedLines(new[] { 10, MapForcedLines.Down, 0, 0, 11, MapForcedLines.Up, 0, 0, 13, 1, 0, 0 }, 3), Is.EqualTo(2), "the exit's row is no event line");
            Assert.That(view.ForcedLinesForChecks.Length, Is.EqualTo(2));
            var list = new MapMarkerList(8);
            Assert.That(view.OwnMarkersForChecks(list), Is.EqualTo(3), "the exit, then the two arrows");
            Assert.That(list[0].Icon, Is.EqualTo(MarkerKind.Exit));
            Assert.That(list[1].Icon, Is.EqualTo(MarkerKind.OneWay));
            Near(new Vector3(100, 50, 100), list[1].Position);
            Near(Vector3.back, MapMarkers.Facing(list[1].Facing));
            Assert.That(list[1].Pinned, Is.False);
            Assert.That(list[2].Icon, Is.EqualTo(MarkerKind.OneWay));
            Near(new Vector3(400, 50, 100), list[2].Position);
        }

        [Test]
        public void WhileTheScriptIsBeingReadTheViewAsksAgain()
        {
            var view = View();
            Show(view, Data());
            int asks = 0;
            MapView.ForcedLinesReader = (map, rows) =>
            {
                asks++;
                Assert.That(map, Is.EqualTo(70), "asked for the room shown");
                rows[0] = 10; rows[1] = MapForcedLines.Down;
                return asks < 3 ? MapForcedLines.Reading : 1;
            };
            view.PollForcedLines(null, 0);
            Assert.That(asks, Is.EqualTo(1), "asked at once");
            Assert.That(view.ForcedLinesForChecks, Is.Empty, "no arrows before the answer");
            view.PollForcedLines(null, MapView.ForcedAskEvery * .5);
            Assert.That(asks, Is.EqualTo(1), "not yet: the next ask is a little later");
            view.PollForcedLines(null, MapView.ForcedAskEvery + .01);
            Assert.That(asks, Is.EqualTo(2));
            Assert.That(view.ForcedLinesForChecks, Is.Empty);
            view.PollForcedLines(null, 2 * MapView.ForcedAskEvery + .02);
            Assert.That(asks, Is.EqualTo(3));
            Assert.That(view.ForcedLinesForChecks.Length, Is.EqualTo(1), "the answer is in: the arrow");
            for (int i = 1; i < 50; i++) view.PollForcedLines(null, 1 + i);
            Assert.That(asks, Is.EqualTo(3), "a room's answer is kept: asked no more");
        }

        [Test]
        public void WithNothingToGetTheViewStopsAsking()
        {
            var view = View();
            Show(view, Data());
            int asks = 0;
            MapView.ForcedLinesReader = (map, rows) => { asks++; return MapForcedLines.None; };
            for (int i = 0; i < 50; i++) view.PollForcedLines(null, i * MapView.ForcedAskEvery * 2);
            Assert.That(asks, Is.EqualTo(1), "-1 (no game, no archive, no export in the plug-in) is the room's answer");
            Assert.That(view.ForcedLinesForChecks, Is.Empty);
        }

        [Test]
        public void ARoomWithoutEventLinesIsNeverAsked()
        {
            var view = View();
            Show(view, Data(Room, 71));
            int asks = 0;
            MapView.ForcedLinesReader = (map, rows) => { asks++; return 0; };
            view.PollForcedLines(null, 0);
            view.PollForcedLines(null, 5);
            Assert.That(asks, Is.EqualTo(0));
            Assert.That(view.ForcedLinesForChecks, Is.Empty);
        }

        [Test]
        public void ANewRoomIsAskedAnew()
        {
            var view = View();
            var data = Data();
            Show(view, data);
            int asks = 0;
            MapView.ForcedLinesReader = (map, rows) => { asks++; rows[0] = 10; rows[1] = MapForcedLines.Up; return 1; };
            view.PollForcedLines(null, 0);
            Assert.That(view.ForcedLinesForChecks.Length, Is.EqualTo(1));
            // the player leaves the room: the view forgets it, its arrows with it
            var away = new Snapshot();
            away.World.Level = "/btlmap/bika/bika00_a/";
            view.LoadRoom(null!, away, false);
            Assert.That(view.ForcedLinesForChecks, Is.Empty);
            Show(view, data);
            view.PollForcedLines(null, 1);
            Assert.That(asks, Is.EqualTo(2), "the room is read again when the player is back");
            Assert.That(view.ForcedLinesForChecks.Length, Is.EqualTo(1));
        }

        [Test]
        public void OnceTheRoomHasItsAnswerThePollAllocatesNothingFrameAfterFrame()
        {
            if (!AllocCounter.Available) Assert.Ignore("this editor has no allocation counter");
            var view = View();
            Show(view, Data());
            view.ApplyForcedLines(new[] { 10, MapForcedLines.Down, 0, 0, 11, MapForcedLines.Up, 0, 0 }, 2);
            long bytes = Allocations.LeastBytes(() =>
            {
                long before = AllocCounter.TotalBytes();
                for (int i = 0; i < Frames; i++) view.PollForcedLines(null, i);
                return AllocCounter.Since(before);
            });
            Assert.That(bytes, Is.EqualTo(0L), "the frame only reads the room's answer");
        }

        [Test]
        public void AskingAgainWhileTheScriptIsReadAllocatesNothing()
        {
            if (!AllocCounter.Available) Assert.Ignore("this editor has no allocation counter");
            var view = View();
            Show(view, Data());
            MapView.ForcedLinesReader = (map, rows) => MapForcedLines.Reading;
            long bytes = Allocations.LeastBytes(() =>
            {
                long before = AllocCounter.TotalBytes();
                for (int i = 0; i < Frames; i++) view.PollForcedLines(null, i * MapView.ForcedAskEvery * 2);
                return AllocCounter.Since(before);
            });
            Assert.That(bytes, Is.EqualTo(0L), "every one of those frames asked");
        }

        [Test]
        public void WithNoGameBehindItTheReadAnswersNothingAndThrowsNot()
        {
            using var game = new FfxGame(false);
            var rows = new int[MapForcedLines.RowInts * 2];
            Assert.That(game.ReadForcedLines(70, rows), Is.EqualTo(MapForcedLines.None));
            Assert.That(game.ReadForcedLines(-1, rows), Is.EqualTo(MapForcedLines.None), "no room number for a u16");
            Assert.That(game.ReadForcedLines(0x10000, rows), Is.EqualTo(MapForcedLines.None));
            Assert.That(game.ReadForcedLines(70, new int[MapForcedLines.RowInts - 1]), Is.EqualTo(MapForcedLines.None), "no whole row fits");
            Assert.That(game.ReadForcedLines(70, null!), Is.EqualTo(MapForcedLines.None));
        }
    }
}
