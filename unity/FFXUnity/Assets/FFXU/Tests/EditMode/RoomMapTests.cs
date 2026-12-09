using System.Collections.Generic;
using FFXU.Runtime;
using FFXU.Runtime.RoomMap;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;

namespace FFXU.Tests.EditMode
{
    /// <summary>Lane B12: the room's data, the floor's geometry, the markers' places and the room map's state.</summary>
    public sealed class RoomMapTests
    {
        // Two events share one map file: a square floor of two open triangles, a strip the player cannot enter
        // (kind 14) beyond it, and section 9's 1000-unit quad as page 7.
        private const string Json = @"{
          ""level"": ""/map/test/test00/"", ""key"": ""test00"",
          ""events"": [
            {""name"": ""test0000"", ""map"": 70, ""mapFile"": ""a/mapout.vpa"", ""script"": {
              ""entrances"": [{""index"": 0, ""position"": [10, -2, 20], ""yaw"": 1.5}, {""index"": 1, ""position"": [30, 0, 5], ""yaw"": 0}],
              ""workers"": [
                {""index"": 1, ""type"": 2, ""line"": [[0, 0, 100], [100, 0, 100]], ""exits"": [{""map"": 20, ""entrance"": 0, ""entry"": 4}]},
                {""index"": 2, ""type"": 2, ""line"": [[0, 0, 100], [100, 0, 100]], ""exits"": [{""map"": 21, ""entrance"": 1, ""entry"": 4}, {""map"": 20, ""entrance"": 2, ""entry"": 4}]},
                {""index"": 3, ""type"": 3, ""box"": [5, 5, null], ""point"": [50, -4, 0], ""exits"": [{""map"": 30, ""entrance"": 0, ""entry"": 2}]},
                {""index"": 4, ""type"": 4, ""exits"": [{""map"": 99, ""entrance"": 0, ""entry"": 2}]},
                {""index"": 5, ""type"": 1, ""model"": ""n030"", ""position"": [1, 2, 3]}
              ]}},
            {""name"": ""test0001"", ""map"": 71, ""mapFile"": ""a/mapout.vpa"", ""script"": {""entrances"": [], ""workers"": []}}
          ],
          ""mapFiles"": {""a/mapout.vpa"": {""sections"": [], ""cameras"": [], ""walkMeshes"": [
            {""page"": 7, ""version"": 4611, ""scale"": 10, ""vertices"": [-500,0,-500, 500,0,-500, 500,0,500, -500,0,500], ""triangles"": [0,1,2,-1,-1,1,0, 0,2,3,-1,-1,0,0]},
            {""page"": 0, ""version"": 4611, ""scale"": 10,
             ""vertices"": [0,0,0, 100,0,0, 100,0,100, 0,0,100, 200,-10,0, 200,-10,100],
             ""triangles"": [0,1,2, -1,3,1, 0,   0,2,3, 0,-1,-1, 0,   1,4,5, -1,-1,3, 14,   1,5,2, 2,-1,0, 14]}
          ]}}
        }";

        private static void Near(Vector3 expected, Vector3 actual, float tolerance = 1e-3f) =>
            Assert.That(Vector3.Distance(expected, actual), Is.LessThan(tolerance), $"expected {expected:F4}, got {actual:F4}");

        // ---- the room's data --------------------------------------------------------------------------------------

        [Test]
        public void TheFloorIsTheLowestPageNotSectionNine()
        {
            var data = MapData.Parse(Json, 70)!;
            Assert.That(data.Level, Is.EqualTo("/map/test/test00/"));
            Assert.That(data.Walk!.TriangleCount, Is.EqualTo(4));
            Assert.That(data.Walk.Vertices.Length, Is.EqualTo(18));
            Assert.That(data.Walk.Blocked(0), Is.False);
            Assert.That(data.Walk.Blocked(2), Is.True, "kind 14 keeps the player out");
            Assert.That(data.Walk.Kind(2), Is.EqualTo(14));
        }

        [Test]
        public void EntrancesAndExitsAreInUnitySpace()
        {
            var data = MapData.Parse(Json, 70)!;
            Assert.That(data.Entrances.Length, Is.EqualTo(2));
            // field y points down: (x, y, z) is (x, -y, z) in Unity
            Near(new Vector3(10, 2, 20), data.Entrances[0].Position);
            Near(GameStateView.FieldPoint(new Vector3(10, -2, 20)), data.Entrances[0].Position);
            Assert.That(data.Entrances[0].Yaw, Is.EqualTo(1.5f));
        }

        [Test]
        public void ExitsOnOneLineMergeAndPlacelessOnesAreLeftOut()
        {
            var data = MapData.Parse(Json, 70)!;
            Assert.That(data.Exits.Length, Is.EqualTo(2), "two triggers on one line are one exit; the trigger with no place is not shown");
            Assert.That(data.Exits[0].IsLine, Is.True);
            Assert.That(data.Exits[0].Maps, Is.EqualTo(new[] { 20, 21 }));
            Near(new Vector3(50, 0, 100), data.Exits[0].Middle);
            Assert.That(data.Exits[1].IsLine, Is.False);
            Near(new Vector3(50, 4, 0), data.Exits[1].Middle);
        }

        [Test]
        public void TheEventOfTheCurrentMapIsUsed()
        {
            var other = MapData.Parse(Json, 71)!;
            Assert.That(other.Exits, Is.Empty);
            Assert.That(other.Walk!.TriangleCount, Is.EqualTo(4), "events of one level share its map file");
            Assert.That(MapData.Parse(Json, 9999)!.Exits.Length, Is.EqualTo(2), "an unknown map number falls back to the first event");
        }

        [TestCase("")]
        [TestCase("not json")]
        [TestCase("{\"level\": \"x\"")]
        public void UnusableAnswersGiveNothing(string json) => Assert.That(MapData.Parse(json, 1), Is.Null);

        [Test]
        public void AWalkMeshWithAVertexOutOfRangeIsRefused()
        {
            string broken = Json.Replace("1,5,2, 2,-1,0, 14", "1,9,2, 2,-1,0, 14");
            Assert.That(MapData.Parse(broken, 70)!.Walk, Is.Null);
        }

        [Test]
        public void PlaceNamesComeByMapNumberInTheCataloguesLanguage()
        {
            const string catalogue = @"{""languages"": [""us""], ""levels"": [
              {""key"": ""a"", ""place"": {""us"": ""Besaid - Port""}, ""events"": [
                {""map"": 70, ""place"": {""us"": ""Besaid - Beach""}}, {""map"": 71, ""place"": {}}, {""map"": 70, ""place"": {""us"": ""later""}}]},
              {""key"": ""b"", ""place"": {}, ""events"": [{""map"": 72, ""place"": {}}]}]}";
            var places = MapData.ParsePlaces(catalogue);
            Assert.That(places[70], Is.EqualTo("Besaid - Beach"));
            Assert.That(places[71], Is.EqualTo("Besaid - Port"), "an event without a place takes its level's");
            Assert.That(places.ContainsKey(72), Is.False, "no name: none is made up");
            Assert.That(MapData.ParsePlaces(""), Is.Empty);
        }

        // ---- the floor's geometry ---------------------------------------------------------------------------------

        [Test]
        public void TheFloorMeshFacesUpAndMarksWhatThePlayerCannotEnter()
        {
            var data = MapData.Parse(Json, 70)!;
            var g = WalkGeometry.Build(data.Walk!, data.Exits, 64);
            Assert.That(g.FloorVertices.Length, Is.EqualTo(12));
            Assert.That(g.FloorIndices.Length, Is.EqualTo(12));
            Assert.That(g.OpenTriangles, Is.EqualTo(2));
            for (int t = 0; t < 4; t++)
            {
                Vector3 a = g.FloorVertices[t * 3], b = g.FloorVertices[t * 3 + 1], c = g.FloorVertices[t * 3 + 2];
                Assert.That(Vector3.Cross(b - a, c - a).y, Is.GreaterThan(0), $"triangle {t} faces up");
                Assert.That(g.FloorColours[t * 3].r, Is.EqualTo(t < 2 ? 0 : 255));
            }
            // the blocked strip rises to y = +10 in Unity (field y -10)
            Assert.That(g.FloorVertices[7].y + g.FloorVertices[8].y, Is.GreaterThan(9));
        }

        [Test]
        public void TheRimFollowsTheOpenFloorsEdges()
        {
            var data = MapData.Parse(Json, 70)!;
            var g = WalkGeometry.Build(data.Walk!, data.Exits, 64);
            // the square's four sides: three without a neighbour, one against the strip the player cannot enter
            Assert.That(g.BorderEdges, Is.EqualTo(4));
            Assert.That(g.Rim.Quads, Is.EqualTo(8), "a flat strip and a fence per edge");
            Assert.That(g.Skirt.Quads, Is.EqualTo(4));
            Assert.That(g.Gates.Quads, Is.EqualTo(1), "only the exit with a line gets a gate");
            Near(new Vector3(50, 0, 50), g.Bounds.center);
            Near(new Vector3(100, 0, 100), g.Bounds.size);
            // the flat rim strips point into the floor
            for (int q = 0; q < g.Rim.Quads; q += 2)
            {
                var edge = (g.Rim.Vertices[q * 4] + g.Rim.Vertices[q * 4 + 1]) * .5f;
                var inward = g.Rim.Normals[q * 4];
                Assert.That(Vector3.Dot(inward, g.Bounds.center - edge), Is.GreaterThan(0), $"rim {q} points inward");
                Assert.That(inward.magnitude, Is.EqualTo(WalkGeometry.RimWidth).Within(1e-3f));
            }
        }

        [Test]
        public void TheFloorFieldKnowsTheDistanceToTheFloorAndItsHeight()
        {
            var data = MapData.Parse(Json, 70)!;
            var g = WalkGeometry.Build(data.Walk!, data.Exits, 128);
            float texel = g.FieldRect.z / g.FieldSize;
            Assert.That(g.SampleField(50, 50).x, Is.EqualTo(0), "on the floor");
            Assert.That(g.SampleField(50, 50).y, Is.EqualTo(0).Within(.01f));
            Assert.That(g.SampleField(-30, 50).x, Is.EqualTo(30).Within(texel * 2), "30 units west of the floor");
            Assert.That(g.SampleField(50, 125).x, Is.EqualTo(25).Within(texel * 2));
            // the strip the player cannot enter is not floor
            Assert.That(g.SampleField(125, 50).x, Is.EqualTo(25).Within(texel * 2));
            Assert.That(g.SampleField(-30, -30).x, Is.EqualTo(30 * Mathf.Sqrt(2)).Within(texel * 3));
        }

        // ---- markers ----------------------------------------------------------------------------------------------

        [TestCase((byte)0, "c001", true, MarkerKind.Player)]
        [TestCase((byte)0, "c002", false, MarkerKind.Party)]
        [TestCase((byte)2, "n030", false, MarkerKind.Person)]
        [TestCase((byte)1, "m334", false, MarkerKind.Creature)]
        [TestCase((byte)3, "s001", false, MarkerKind.Creature)]
        [TestCase((byte)5, "f001", false, MarkerKind.SaveSphere)]
        [TestCase((byte)5, "f002", false, MarkerKind.Chest)]
        [TestCase((byte)5, "f170", false, MarkerKind.Chest)]
        [TestCase((byte)5, "f069", false, MarkerKind.None)]
        [TestCase((byte)4, "w041", false, MarkerKind.None)]
        [TestCase((byte)6, "k001", false, MarkerKind.None)]
        public void ActorsAreMarkedByKindAndModel(byte kind, string model, bool player, MarkerKind expected) =>
            Assert.That(MapMarkers.Classify(kind, model, player), Is.EqualTo(expected));

        [Test]
        public void HiddenByTheGameIsNotMarkedButCulledByDistanceIs()
        {
            var actor = new FFXU.Api.Actor { Alpha = 1 };
            actor.World[0] = actor.World[5] = actor.World[10] = .001f;
            Assert.That(MapMarkers.Present(actor), Is.True);
            actor.Hidden = 8; Assert.That(MapMarkers.Present(actor), Is.True, "the distance cull");
            actor.Hidden = 0x20; Assert.That(MapMarkers.Present(actor), Is.True);
            actor.Hidden = 1; Assert.That(MapMarkers.Present(actor), Is.False, "hidden by an event");
            actor.Hidden = 0x10; Assert.That(MapMarkers.Present(actor), Is.False, "hidden by a battle");
            actor.Hidden = 0; actor.Alpha = 0; Assert.That(MapMarkers.Present(actor), Is.False);
            actor.Alpha = 1; actor.World[0] = actor.World[5] = actor.World[10] = 0;
            Assert.That(MapMarkers.Present(actor), Is.False, "parked at zero size");
        }

        [Test]
        public void AFieldPointLandsWhereTheCameraPutsIt()
        {
            var size = new Vector2(400, 300);
            var pose = new MapPose(MapData.World(10, -5, 20), 0, 90, 200, 30);
            var projector = new MapProjector(pose, size, 500);
            Assert.That(projector.Project(MapData.World(10, -5, 20), out var centre), Is.True);
            Assert.That(centre.magnitude, Is.LessThan(.01f), "the target is the picture's centre");
            // looking straight down with yaw 0: +z is up on the screen and +x is right
            float perUnit = size.y * .5f / (200 * Mathf.Tan(15 * Mathf.Deg2Rad));
            projector.Project(MapData.World(10, -5, 50), out var north);
            Assert.That(north.x, Is.EqualTo(0).Within(.01f));
            Assert.That(north.y, Is.EqualTo(30 * perUnit).Within(.05f));
            projector.Project(MapData.World(40, -5, 20), out var east);
            Assert.That(east.x, Is.EqualTo(30 * perUnit).Within(.05f));
            Assert.That(east.y, Is.EqualTo(0).Within(.01f));
            // a quarter turn: what was right is now up
            var turned = new MapProjector(new MapPose(pose.Target, 90, 90, 200, 30), size, 500);
            turned.Project(MapData.World(40, -5, 20), out var ahead);
            Assert.That(ahead.y, Is.EqualTo(30 * perUnit).Within(.05f));
            Assert.That(ahead.x, Is.EqualTo(0).Within(.05f));
            // higher ground (field y is down) comes nearer the camera, so it spreads from the centre
            projector.Project(MapData.World(40, -55, 20), out var raised);
            Assert.That(raised.x, Is.GreaterThan(east.x));
            Assert.That(projector.Project(pose.Eye + Vector3.up * 50, out _), Is.False, "behind the camera");
        }

        [Test]
        public void TheTiltedCameraKeepsItsTargetCentredAndItsHeadingUp()
        {
            var pose = new MapPose(new Vector3(3, 4, 5), 40, 56, 300, 30);
            var projector = new MapProjector(pose, new Vector2(256, 256), 500);
            projector.Project(pose.Target, out var centre);
            Assert.That(centre.magnitude, Is.LessThan(.01f));
            var ahead = Quaternion.Euler(0, 40, 0) * Vector3.forward;
            projector.Project(pose.Target + ahead * 20, out var up);
            Assert.That(Mathf.Abs(up.x), Is.LessThan(.05f));
            Assert.That(up.y, Is.GreaterThan(1));
            Assert.That(MapPose.Heading(ahead, 0), Is.EqualTo(40).Within(1e-3f));
            Assert.That(MapPose.Heading(Vector3.up, 12), Is.EqualTo(12), "a camera looking straight down keeps the last heading");
        }

        [Test]
        public void FacingTurnsFromEastTowardsNorth()
        {
            Near(Vector3.right, MapMarkers.Facing(0));
            Near(Vector3.forward, MapMarkers.Facing(Mathf.PI / 2));
        }

        [Test]
        public void MarkersBeyondTheRimArePinnedOrDropped()
        {
            Assert.That(MapMarkers.PlaceInCircle(new Vector2(10, 5), 100, 8, false, out var inside, out float alpha, out bool pinned), Is.True);
            Assert.That(inside, Is.EqualTo(new Vector2(10, 5)));
            Assert.That(alpha, Is.EqualTo(1));
            Assert.That(pinned, Is.False);
            Assert.That(MapMarkers.PlaceInCircle(new Vector2(300, 0), 100, 8, false, out _, out _, out _), Is.False, "people beyond the rim are not shown");
            Assert.That(MapMarkers.PlaceInCircle(new Vector2(0, -300), 100, 8, true, out var rim, out alpha, out pinned), Is.True);
            Assert.That(pinned, Is.True);
            Assert.That(Vector2.Distance(rim, new Vector2(0, -92)), Is.LessThan(1e-3f));
            Assert.That(alpha, Is.InRange(.55f, .999f));
            MapMarkers.PlaceInCircle(new Vector2(0, -5000), 100, 8, true, out _, out float far, out _);
            Assert.That(far, Is.EqualTo(.55f).Within(1e-4f), "far exits stay readable");
        }

        private sealed class Pings : IMapMarkerSource
        {
            public void Collect(MapMarkerList markers)
            {
                var ping = MapMarker.AtField(MarkerKind.Ping, new Vector3(10, -5, 20));
                ping.Label = "Rikku";
                markers.Add(ping);
            }
        }

        [Test]
        public void OtherSourcesAddMarkersThroughTheSameList()
        {
            var source = new Pings();
            MapMarkers.Register(source);
            MapMarkers.Register(source);
            try
            {
                Assert.That(MapMarkers.Sources, Has.Count.EqualTo(1), "registered once");
                var list = new MapMarkerList(2);
                MapMarkers.Sources[0].Collect(list);
                Assert.That(list.Count, Is.EqualTo(1));
                Near(new Vector3(10, 5, 20), list[0].Position);
                Assert.That(list[0].Icon, Is.EqualTo(MarkerKind.Ping));
                Assert.That(list[0].Label, Is.EqualTo("Rikku"));
                Assert.That(list[0].Pinned, Is.True, "a ping beyond the edge stays on the rim");
                Assert.That(list[0].Layer, Is.EqualTo(3));
                Assert.That(list.Add(MapMarker.Of(MarkerKind.Person, Vector3.zero)), Is.True);
                Assert.That(list.Add(MapMarker.Of(MarkerKind.Person, Vector3.zero)), Is.False, "a full list drops, it never grows");
                Assert.That(list.Count, Is.EqualTo(2));
            }
            finally { MapMarkers.Unregister(source); }
            Assert.That(MapMarkers.Sources, Is.Empty);
        }

        [Test]
        public void MarkersTakeTheirIconsDefaults()
        {
            Assert.That(MapMarker.Of(MarkerKind.Exit, Vector3.zero).Layer, Is.EqualTo(0));
            Assert.That(MapMarker.Of(MarkerKind.Person, Vector3.zero).Pinned, Is.False);
            Assert.That(MapMarker.Of(MarkerKind.Chest, Vector3.zero).Pinned, Is.True);
            Assert.That(MapMarker.Of(MarkerKind.Player, Vector3.zero).Layer, Is.EqualTo(4), "the player is drawn last");
            Assert.That(float.IsNaN(MapMarker.Of(MarkerKind.Party, Vector3.zero).Facing), Is.True);
            Assert.That(MapMarker.Of(MarkerKind.SaveSphere, Vector3.zero).Colour, Is.EqualTo(MapMarkers.Colour(MarkerKind.SaveSphere)));
        }

        // ---- the room map's camera and state -----------------------------------------------------------------------

        [Test]
        public void TheRoomMapFramesTheWholeRoom()
        {
            var bounds = new Bounds(new Vector3(0, 10, 0), new Vector3(400, 60, 900));
            foreach (float yaw in new[] { 0f, 35f, 90f, 200f })
            {
                float distance = MapPose.DistanceToFrame(bounds, yaw, 52, 30, 16f / 9, .8f);
                var projector = new MapProjector(new MapPose(bounds.center, yaw, 52, distance, 30), new Vector2(1600, 900), 900);
                float reach = 0;
                for (int i = 0; i < 8; i++)
                {
                    var corner = bounds.center + Vector3.Scale(bounds.extents, new Vector3((i & 1) * 2 - 1, (i >> 1 & 1) * 2 - 1, (i >> 2 & 1) * 2 - 1));
                    Assert.That(projector.Project(corner, out var at), Is.True);
                    reach = Mathf.Max(reach, Mathf.Max(Mathf.Abs(at.x) / 800, Mathf.Abs(at.y) / 450));
                }
                Assert.That(reach, Is.EqualTo(.8f).Within(.005f), $"yaw {yaw}: the room touches the frame's inner margin");
            }
        }

        [Test]
        public void TheRoomMapCentresAndFillsOnTheFloorsOutline()
        {
            var data = MapData.Parse(Json, 70)!;
            var g = WalkGeometry.Build(data.Walk!, data.Exits, 32);
            Assert.That(g.Hull.Length, Is.EqualTo(4), "the square floor's four corners; the strip the player cannot enter is not framed");
            // an L-shaped outline far from the given centre
            var outline = new[] { new Vector3(100, 0, 0), new Vector3(700, 5, 0), new Vector3(700, 0, 200), new Vector3(300, 20, 900), new Vector3(100, 0, 900) };
            foreach (float yaw in new[] { 0f, 60f, 215f })
            {
                var pose = MapPose.Frame(outline, new Vector3(0, 0, 0), yaw, 52, 30, 16f / 9, .8f);
                var projector = new MapProjector(pose, new Vector2(1600, 900), 900);
                float left = 1, right = -1, bottom = 1, top = -1;
                foreach (var point in outline)
                {
                    Assert.That(projector.Project(point, out var at), Is.True);
                    left = Mathf.Min(left, at.x / 800); right = Mathf.Max(right, at.x / 800);
                    bottom = Mathf.Min(bottom, at.y / 450); top = Mathf.Max(top, at.y / 450);
                }
                Assert.That(Mathf.Max(Mathf.Max(-left, right), Mathf.Max(-bottom, top)), Is.EqualTo(.8f).Within(.03f), $"yaw {yaw}: fills the frame to its margin");
                Assert.That(Mathf.Abs(left + right), Is.LessThan(.06f), $"yaw {yaw}: centred across");
                Assert.That(Mathf.Abs(bottom + top), Is.LessThan(.06f), $"yaw {yaw}: centred up and down");
            }
        }

        [Test]
        public void TheRoomMapKeepsTheRoomClearOfTheTitleAndTheLegend()
        {
            var outline = new[] { new Vector3(-300, 0, -900), new Vector3(250, 0, -900), new Vector3(400, 30, 700), new Vector3(-300, 0, 500) };
            // the window the panel leaves: narrower, and lower than the middle (a title above, a legend below)
            var window = new Rect(-.9f, -.8f, 1.8f, 1.5f);
            foreach (float yaw in new[] { 0f, 135f, 290f })
            {
                var pose = MapPose.Frame(outline, new Vector3(50, 0, 60), yaw, 52, 30, 1.72f, window);
                var projector = new MapProjector(pose, new Vector2(1720, 1000), 1600);
                float left = 2, right = -2, bottom = 2, top = -2;
                foreach (var point in outline)
                {
                    Assert.That(projector.Project(point, out var at), Is.True);
                    left = Mathf.Min(left, at.x / 860); right = Mathf.Max(right, at.x / 860);
                    bottom = Mathf.Min(bottom, at.y / 500); top = Mathf.Max(top, at.y / 500);
                }
                Assert.That(left, Is.GreaterThan(window.xMin - .02f), $"yaw {yaw}: inside on the left");
                Assert.That(right, Is.LessThan(window.xMax + .02f), $"yaw {yaw}: inside on the right");
                Assert.That(bottom, Is.GreaterThan(window.yMin - .02f), $"yaw {yaw}: above the legend");
                Assert.That(top, Is.LessThan(window.yMax + .02f), $"yaw {yaw}: below the title");
                Assert.That((left + right) * .5f, Is.EqualTo(window.center.x).Within(.04f), $"yaw {yaw}: centred across the window");
                Assert.That((bottom + top) * .5f, Is.EqualTo(window.center.y).Within(.04f), $"yaw {yaw}: centred up and down the window");
                Assert.That(Mathf.Max((right - left) / window.width, (top - bottom) / window.height), Is.EqualTo(1).Within(.04f), $"yaw {yaw}: fills the window one way");
            }
        }

        [Test]
        public void ThingsPartAndWhatThePlayerStandsOnStaysUnderTheArrow()
        {
            // the player on an exit, a second exit half under the arrow, a chest just beside it, a person, a chest far
            // off, a marker that is not drawn, and a save sphere on the very spot the player stands on
            var at = new[] { new Vector2(100, 50), new Vector2(102, 51), new Vector2(109, 50), new Vector2(100, 62), new Vector2(104, 52), new Vector2(400, 0), new Vector2(100, 50), new Vector2(99, 49) };
            var radius = new[] { 10f, 7, 7, 6, 4, 6, 7, 7 };
            const byte thing = MapMarkers.Drawn | MapMarkers.Thing, ground = thing | MapMarkers.Ground;
            var how = new byte[] { MapMarkers.Drawn, ground, ground, thing, MapMarkers.Drawn, thing, 0, thing };
            var clear = new float[at.Length];
            MapMarkers.Spread(at, radius, how, clear, at.Length, 0, 2);
            Assert.That(at[0], Is.EqualTo(new Vector2(100, 50)), "the player stays");
            Assert.That(at[1], Is.EqualTo(new Vector2(102, 51)), "the exit the player stands on stays, under the arrow");
            Assert.That(how[1] & MapMarkers.Held, Is.Not.Zero, "and is marked as held");
            Assert.That(Vector2.Distance(at[2], at[0]), Is.InRange(14f, 30f), "the exit half under the arrow moves most of the way out");
            Assert.That(how[2] & MapMarkers.Held, Is.Zero);
            Assert.That(Vector2.Distance(at[3], at[0]), Is.GreaterThanOrEqualTo(17.9f), "the chest beside the arrow is clear of it");
            Assert.That(Vector2.Distance(at[2], at[3]), Is.GreaterThanOrEqualTo(14f), "and the two are clear of each other");
            Assert.That(Vector2.Distance(at[3], at[0]), Is.LessThan(45), "but still beside the spot");
            Assert.That(at[4], Is.EqualTo(new Vector2(104, 52)), "people stay where they stand");
            Assert.That(at[5], Is.EqualTo(new Vector2(400, 0)), "a marker with room is not moved");
            Assert.That(at[6], Is.EqualTo(new Vector2(100, 50)), "a marker that is not drawn is not moved");
            Assert.That(Vector2.Distance(at[7], at[0]), Is.GreaterThanOrEqualTo(18.9f), "a save sphere is never left under the arrow");
            Assert.That(how[7] & MapMarkers.Held, Is.Zero);
            for (int i = 2; i < 8; i++)
                for (int j = i + 1; j < 8; j++)
                    if ((how[i] & thing) == thing && (how[j] & thing) == thing)
                        Assert.That(Vector2.Distance(at[i], at[j]), Is.GreaterThanOrEqualTo(radius[i] + radius[j] + 1f), $"things {i} and {j} are clear of each other");
            // walking up to a thing does not make it jump: a little further in, a little less moved
            float before = float.MaxValue;
            for (float d = 10; d >= 5; d -= .25f)
            {
                var pair = new[] { Vector2.zero, new Vector2(d, 0) };
                MapMarkers.Spread(pair, new[] { 10f, 7f }, new[] { MapMarkers.Drawn, ground }, new float[2], 2, 0, 2);
                Assert.That(pair[1].x, Is.LessThanOrEqualTo(before + 1e-3f), $"at {d}");
                Assert.That(before == float.MaxValue || before - pair[1].x < 3.5f, Is.True, $"at {d}: no jump ({before} to {pair[1].x})");
                before = pair[1].x;
            }
            // the same input gives the same picture: no flicker
            var again = new[] { new Vector2(100, 50), new Vector2(120, 50), new Vector2(120, 50) };
            MapMarkers.Spread(again, radius, new[] { MapMarkers.Drawn, thing, thing }, new float[3], 3, 0, 2);
            var third = new[] { new Vector2(100, 50), new Vector2(120, 50), new Vector2(120, 50) };
            MapMarkers.Spread(third, radius, new[] { MapMarkers.Drawn, thing, thing }, new float[3], 3, 0, 2);
            Assert.That(again, Is.EqualTo(third));
            Assert.That(Vector2.Distance(again[1], again[2]), Is.GreaterThanOrEqualTo(14f), "two things on one spot part");
            // without a player the things still part
            var alone = new[] { new Vector2(0, 0), new Vector2(0, 0) };
            MapMarkers.Spread(alone, new[] { 5f, 5f }, new[] { thing, thing }, new float[2], 2, -1, 2);
            Assert.That(Vector2.Distance(alone[0], alone[1]), Is.GreaterThanOrEqualTo(11.9f));
        }

        private static readonly Rect Panel = Rect.MinMaxRect(-800, -360, 800, 400);

        private static void AssertClear(MapLabels.Placed placed, Rect own, Rect[] taken, int count, string what)
        {
            Assert.That(placed.Fits, Is.True, what + ": a free place was found");
            Assert.That(MapLabels.Within(Panel, placed.Label), Is.True, what + ": the label is inside the panel");
            for (int i = 0; i < count; i++)
            {
                if (MapLabels.Within(own, taken[i])) continue;
                Assert.That(placed.Label.Overlaps(taken[i]), Is.False, $"{what}: the label covers nothing ({i})");
                Assert.That(placed.Leader.Overlaps(taken[i]), Is.False, $"{what}: the line crosses nothing ({i})");
            }
            // the line joins the group's edge to the label and stays outside the group
            Assert.That(placed.Leader.width * placed.Leader.height, Is.GreaterThan(0), what + ": there is a line");
            var inner = Rect.MinMaxRect(own.xMin + .5f, own.yMin + .5f, own.xMax - .5f, own.yMax - .5f);
            Assert.That(placed.Leader.Overlaps(inner), Is.False, what + ": the line does not run through its own group");
        }

        [Test]
        public void ALabelSitsAboveItsMarkerWhenNothingIsInTheWay()
        {
            var spot = new Rect(-8, 92, 16, 16);
            var taken = new[] { spot };
            var placed = MapLabels.Place(spot, new Vector2(150, 25), taken, 1, Panel, 9, 34);
            AssertClear(placed, spot, taken, 1, "alone");
            Assert.That(placed.Label.yMax, Is.EqualTo(spot.yMin - 9).Within(1e-3f), "above, near");
            Assert.That(placed.Label.center.x, Is.EqualTo(spot.center.x).Within(1e-3f));
            Assert.That(placed.Leader.yMax, Is.EqualTo(spot.yMin).Within(1e-3f), "the line ends on the marker's edge");
        }

        [Test]
        public void NoLabelOrLineCrossesThePlayersArrowItsTagOrAnotherMarker()
        {
            // the player stands on an exit: the arrow, the tag under it, the exit under the arrow, a save sphere to
            // the right, people above, and a second exit a little way off
            var arrow = new Rect(88, 188, 24, 24);
            var tag = new Rect(76, 215, 48, 20);
            var exit = new Rect(92, 193, 16, 16);
            var sphere = new Rect(115, 190, 18, 18);
            var person = new Rect(94, 150, 10, 10);
            var other = new Rect(40, 262, 16, 16);
            var taken = new Rect[16];
            int n = 0;
            taken[n++] = arrow; taken[n++] = tag; taken[n++] = exit; taken[n++] = sphere; taken[n++] = person; taken[n++] = other;
            var group = MapLabels.Union(MapLabels.Union(arrow, tag), exit);
            var first = MapLabels.Place(group, new Vector2(150, 25), taken, n, Panel, 9, 34);
            AssertClear(first, group, taken, n, "the exit under the player");
            Assert.That(first.Label.xMax, Is.LessThan(group.xMin), "on the side away from the save sphere");
            Assert.That(first.Leader.Overlaps(arrow) || first.Leader.Overlaps(tag), Is.False, "the line never crosses the arrow or its tag");
            taken[n++] = first.Label; taken[n++] = first.Leader;
            // the second exit's label keeps clear of all of that, the first label and its line too
            var second = MapLabels.Place(other, new Vector2(170, 25), taken, n, Panel, 9, 34);
            AssertClear(second, other, taken, n, "the exit beside it");
            Assert.That(second.Label.Overlaps(first.Label), Is.False);
            taken[n++] = second.Label; taken[n++] = second.Leader;
            // a marker straight above an exit: the line does not go through it
            var below = new Rect(292, 100, 16, 16);
            var above = new Rect(294, 70, 12, 12);
            taken[n++] = below; taken[n++] = above;
            var third = MapLabels.Place(below, new Vector2(120, 25), taken, n, Panel, 9, 34);
            AssertClear(third, below, taken, n, "an exit under another marker");
            Assert.That(third.Leader.Overlaps(above), Is.False);
        }

        [Test]
        public void ALabelWithNoFreeSideSaysSoAndStaysInThePanel()
        {
            var spot = new Rect(-8, -8, 16, 16);
            var taken = new[] { new Rect(-400, -200, 800, 400) };
            var placed = MapLabels.Place(spot, new Vector2(150, 25), taken, 1, Panel, 9, 34);
            Assert.That(placed.Fits, Is.False);
            Assert.That(placed.Label.xMin, Is.GreaterThanOrEqualTo(Panel.xMin));
            Assert.That(placed.Label.xMax, Is.LessThanOrEqualTo(Panel.xMax));
            // at the panel's edge the label takes a side that is inside
            var edge = new Rect(Panel.xMax - 30, -340, 16, 16);
            var corner = MapLabels.Place(edge, new Vector2(150, 25), new[] { edge }, 1, Panel, 9, 34);
            Assert.That(corner.Fits, Is.True);
            Assert.That(MapLabels.Within(Panel, corner.Label), Is.True);
        }

        // ---- the independent review's findings (2026-12-04) ---------------------------------------------------------

        [Test]
        public void ShapesKeepClearByWhatTheyCoverNotByTheirRadii()
        {
            // the arrow's point and a save sphere's ring reach well past their radii: the review measured them touching
            float arrow = 9.9f, sphere = 6.9f, chest = 6.3f;
            var at = new[] { new Vector2(0, 0), new Vector2(3, 12), new Vector2(4, 12) };
            var radius = new[] { arrow, sphere, chest };
            var extent = new[] { arrow * MapMarkers.Reach(MarkerKind.Player), sphere * MapMarkers.Reach(MarkerKind.SaveSphere), chest * MapMarkers.Reach(MarkerKind.Chest) };
            const byte thing = MapMarkers.Drawn | MapMarkers.Thing;
            MapMarkers.Spread(at, radius, new[] { MapMarkers.Drawn, thing, thing }, new float[3], 3, 0, 1.5f, extent);
            Assert.That(Vector2.Distance(at[1], at[0]), Is.GreaterThanOrEqualTo(extent[0] + extent[1] + 1.4f), "the sphere's ring is clear of the arrow's point");
            Assert.That(Vector2.Distance(at[2], at[0]), Is.GreaterThanOrEqualTo(extent[0] + extent[2] + 1.4f), "the chest too");
            Assert.That(Vector2.Distance(at[1], at[2]), Is.GreaterThanOrEqualTo(extent[1] + extent[2] + 1.2f), "and the two things' outlines do not meet");
            // what the shader draws: the dart's point at 1.2 radii and the ring at 1.31, each with its outline of .26 and a pixel
            Assert.That(MapMarkers.Reach(MarkerKind.Player), Is.GreaterThanOrEqualTo(1.2f + .26f + .1f));
            Assert.That(MapMarkers.Reach(MarkerKind.SaveSphere), Is.GreaterThanOrEqualTo(1.31f + .26f + .1f));
            Assert.That(MapMarkers.Reach(MarkerKind.Exit), Is.GreaterThanOrEqualTo(1.1f + .26f + .1f));
        }

        [Test]
        public void ThePlayersTagMovesOffAMarkerAndOutOfTheLegend()
        {
            var bounds = Rect.MinMaxRect(-600, -280, 600, 300);
            Rect Below(Vector2 me) => new(me.x - 22, me.y + 16, 44, 18);
            Rect Above(Vector2 me) => new(me.x - 22, me.y - 34, 44, 18);
            Rect Right(Vector2 me) => new(me.x + 18, me.y - 9, 44, 18);
            Rect Left(Vector2 me) => new(me.x - 62, me.y - 9, 44, 18);
            var spots = new Rect[8];
            int Side(Vector2 me, int count, int current) => MapLabels.TagSide(Below(me), Above(me), Right(me), Left(me), spots, 2, count, bounds, current);
            var here = new Vector2(100, 100);
            // nothing near: below
            Assert.That(Side(here, 2, 1), Is.EqualTo(1));
            // an exit just below the arrow (the review's blocker: its diamond was hidden under the tag): above
            spots[2] = new Rect(92, 118, 16, 16);
            Assert.That(Side(here, 3, 1), Is.EqualTo(-1));
            // a save sphere above as well: beside the arrow
            spots[3] = new Rect(96, 68, 20, 20);
            Assert.That(Side(here, 4, 1), Is.EqualTo(2));
            // a chest on the right too: on the left
            spots[4] = new Rect(120, 92, 16, 16);
            Assert.That(Side(here, 5, 1), Is.EqualTo(-2));
            // and something on the left: no tag at all, rather than one over a marker
            spots[5] = new Rect(60, 92, 16, 16);
            Assert.That(Side(here, 6, 1), Is.EqualTo(0));
            // near the panel's bottom the tag would run into the legend: above
            Assert.That(Side(new Vector2(0, 290), 2, 1), Is.EqualTo(-1));
            // once above or beside, it stays there while that is free: no flipping as a marker passes
            Assert.That(Side(here, 2, -1), Is.EqualTo(-1));
            Assert.That(Side(here, 2, 2), Is.EqualTo(2));
            // the first two places are the arrow's and the tag's own: never counted
            spots[0] = Below(here); spots[1] = Below(here);
            Assert.That(Side(here, 2, 1), Is.EqualTo(1));
        }

        [Test]
        public void AnExitBelowThePlayerIsNamedClearOfTheArrowTheTagAndTheSphere()
        {
            // the review's picture (besaid/room-above.png): the exit just under the arrow, a save sphere above it; the
            // tag has no free side there, so the group is the arrow and the exit, and the label must cover neither
            var arrow = new Rect(84, 84, 32, 32);
            var exit = new Rect(90, 112, 20, 20);
            var sphere = new Rect(108, 56, 24, 24);
            var group = MapLabels.Union(arrow, exit);
            var taken = new[] { arrow, arrow, exit, sphere };
            var placed = MapLabels.Place(group, new Vector2(143, 25), taken, 4, Panel, 9, 34);
            AssertClear(placed, group, taken, 4, "the exit below the player");
            Assert.That(placed.Label.Overlaps(arrow) || placed.Label.Overlaps(sphere) || placed.Label.Overlaps(exit), Is.False);
        }

        [Test]
        public void ALabelWithNoRoomBesideItsMarkerTriesFurtherOutAndToTheSide()
        {
            // a marker below, labels left and right, and something low above it: the eight places next to it are taken
            var spot = new Rect(-8, -8, 16, 16);
            var below = new Rect(-100, 12, 200, 60);
            Rect right = new(20, -14, 190, 28), left = new(-210, -14, 190, 28);
            var taken = new[] { spot, below, right, left, new Rect(-100, -70, 84, 60) };
            var placed = MapLabels.Place(spot, new Vector2(150, 25), taken, 5, Panel, 9, 34);
            Assert.That(placed.Fits, Is.True, "above, twice as far out");
            Assert.That(placed.Label.yMax, Is.LessThan(-70));
            for (int i = 1; i < 5; i++)
            {
                Assert.That(placed.Label.Overlaps(taken[i]), Is.False, $"the label covers nothing ({i})");
                Assert.That(placed.Leader.Overlaps(taken[i]), Is.False, $"the line crosses nothing ({i})");
            }
            // a tall thing up the left side: no centred place above is free at any height, so the label goes up and to the right
            taken[4] = new Rect(-100, -200, 84, 190);
            placed = MapLabels.Place(spot, new Vector2(150, 25), taken, 5, Panel, 9, 34);
            Assert.That(placed.Fits, Is.True, "above, to the side");
            Assert.That(placed.Label.xMin, Is.GreaterThan(taken[4].xMax));
            for (int i = 1; i < 5; i++)
            {
                Assert.That(placed.Label.Overlaps(taken[i]), Is.False, $"to the side: the label covers nothing ({i})");
                Assert.That(placed.Leader.Overlaps(taken[i]), Is.False, $"to the side: the line crosses nothing ({i})");
            }
            Assert.That(placed.Leader.xMin, Is.GreaterThanOrEqualTo(placed.Label.xMin).And.LessThanOrEqualTo(placed.Label.xMax), "the line still meets its label");
            // an exit just under the compass: its name does not go over the needle, whatever else fails
            var compass = new Rect(600, -300, 84, 62);
            var under = new Rect(630, -232, 16, 16);
            var named = MapLabels.Place(under, new Vector2(150, 25), new[] { under, compass }, 2, Panel, 9, 34);
            Assert.That(named.Fits, Is.True);
            Assert.That(named.Label.Overlaps(compass) || named.Leader.Overlaps(compass), Is.False);
        }

        [Test]
        public void ThePlayersTagKeepsOffTheCompass()
        {
            // the re-review's finding: after a pan that puts the player under the compass, the tag below the arrow covered its needle
            var panel = new Vector2(1088, 632);
            var free = Rect.MinMaxRect(-panel.x * .5f + 14, -panel.y * .5f + 84, panel.x * .5f - 14, panel.y * .5f - 52);
            var compass = MapView.CompassBox(panel);
            var spots = new Rect[4];
            spots[2] = compass;
            Rect Tag(Vector2 me, int side) => side switch
            {
                1 => new Rect(me.x - 22, me.y + 16, 44, 18),
                -1 => new Rect(me.x - 22, me.y - 34, 44, 18),
                2 => new Rect(me.x + 18, me.y - 9, 44, 18),
                _ => new Rect(me.x - 62, me.y - 9, 44, 18)
            };
            // every place of the arrow over and around the compass: wherever the tag goes, it is clear of it and inside the free area
            int shown = 0;
            for (float x = compass.xMin - 70; x <= panel.x * .5f; x += 7)
                for (float y = -panel.y * .5f; y <= compass.yMax + 60; y += 7)
                {
                    var me = new Vector2(x, y);
                    int side = MapLabels.TagSide(Tag(me, 1), Tag(me, -1), Tag(me, 2), Tag(me, -2), spots, 2, 3, free, 1);
                    if (side == 0) continue;
                    shown++;
                    Assert.That(Tag(me, side).Overlaps(compass), Is.False, $"the tag at {me}, side {side}");
                    Assert.That(MapLabels.Within(free, Tag(me, side)), Is.True, $"the tag at {me}, side {side}");
                }
            Assert.That(shown, Is.GreaterThan(50));
            // straight above the compass's caption the tag used to drop onto it: now it goes elsewhere or is hidden
            var under = new Vector2(compass.center.x, compass.yMin + 20);
            Assert.That(MapLabels.TagSide(Tag(under, 1), Tag(under, -1), Tag(under, 2), Tag(under, -2), spots, 2, 3, free, 1), Is.Not.EqualTo(1));
        }

        [Test]
        public void MarkersUnderTheTitleTheBadgeTheCompassAndTheLegendAreNotDrawn()
        {
            var panel = new Vector2(1088, 632);
            var head = new Vector2(260, 56);
            Rect Dot(float x, float y) => new Rect(x - 5, y - 5, 10, 10);
            Assert.That(MapView.UnderChrome(Dot(0, 0), panel, head), Is.False, "the middle of the panel");
            Assert.That(MapView.UnderChrome(Dot(-panel.x * .5f + 100, -panel.y * .5f + 50), panel, head), Is.True, "under the title");
            Assert.That(MapView.UnderChrome(Dot(-panel.x * .5f + 24 + 260 + 30, -panel.y * .5f + 50), panel, head), Is.False, "right of the title");
            Assert.That(MapView.UnderChrome(Dot(-panel.x * .5f + 100, -panel.y * .5f + 16 + 56 + 20), panel, head), Is.False, "below the title");
            Assert.That(MapView.UnderChrome(Dot(panel.x * .5f - 70, -panel.y * .5f + 34), panel, head), Is.True, "under the badge");
            Assert.That(MapView.UnderChrome(Dot(panel.x * .5f - 70, -panel.y * .5f + 80), panel, head), Is.True, "under the compass");
            Assert.That(MapView.UnderChrome(Dot(panel.x * .5f - 70, -panel.y * .5f + 140), panel, head), Is.False, "below the compass");
            Assert.That(MapView.UnderChrome(Dot(0, panel.y * .5f - 30), panel, head), Is.True, "under the legend");
            Assert.That(MapView.UnderChrome(Dot(0, panel.y * .5f - 60), panel, head), Is.False, "just above the legend");
            // the compass lies inside what is cleared for the corner, so no marker shows through its ring
            Assert.That(MapLabels.Within(MapView.CornerBox(panel), MapView.CompassBox(panel)), Is.True);
        }

        [Test]
        public void TwoExitsNamesKeepAGapBetweenThem()
        {
            // two doors one above the other on the panel's left: their names stacked 5 px apart and read as one block
            var bounds = Rect.MinMaxRect(-500, -250, 500, 250);
            var size = new Vector2(112, 25);
            var taken = new Rect[8];
            var first = new Rect(-8, -8, 16, 16);
            var second = new Rect(-8, 20, 16, 16);
            taken[0] = first; taken[1] = second;
            var a = MapLabels.Place(first, size, taken, 2, bounds, 8, 22);
            Assert.That(a.Fits, Is.True);
            taken[2] = MapLabels.Grown(a.Label, 6); taken[3] = a.Leader;
            var b = MapLabels.Place(second, size, taken, 4, bounds, 8, 22);
            Assert.That(b.Fits, Is.True);
            float dx = Mathf.Max(0, Mathf.Max(a.Label.xMin - b.Label.xMax, b.Label.xMin - a.Label.xMax));
            float dy = Mathf.Max(0, Mathf.Max(a.Label.yMin - b.Label.yMax, b.Label.yMin - a.Label.yMax));
            Assert.That(Mathf.Max(dx, dy), Is.GreaterThanOrEqualTo(6 - 1e-3f));
        }

        [Test]
        public void TheMinimapsCaptionStaysOnTheScreen()
        {
            // centred under the circle (its middle 109 units from a 1280-unit root's right edge)
            Assert.That(MapView.CaptionLeft(1171, 120, 1280, 22), Is.EqualTo(1111).Within(1e-3f));
            // "Macalania Woods - To T. Plains" (about 236 units wide) ran 8 units off the right edge
            float left = MapView.CaptionLeft(1171, 236, 1280, 22);
            Assert.That(left + 236, Is.LessThanOrEqualTo(1280 - 22 + 1e-3f));
            // the smallest minimap (120 units), a 24-letter name
            left = MapView.CaptionLeft(1198, 198, 1280, 22);
            Assert.That(left + 198, Is.LessThanOrEqualTo(1280 - 22 + 1e-3f));
            // wider than the screen: its start stays in view
            Assert.That(MapView.CaptionLeft(200, 500, 320, 22), Is.EqualTo(22));
        }

        [Test]
        public void AnInteriorsReachStopsHalfWayToItsGeometrysEdge()
        {
            // the Crusaders Lodge: its floor (with the porch) about 80 by 245 units; its geometry ends 28 beyond the
            // floor at the sides and 63 at the back, where the window's forest backdrop stands 33 and more from the floor
            var floor = new Bounds(new Vector3(0, 0, -20), new Vector3(80, 10, 245));
            var shell = new Bounds(new Vector3(0, 20, 4), new Vector3(136, 76, 288));
            float reach = WalkGeometry.ReachWithin(WalkGeometry.Reach(floor), floor, shell);
            Assert.That(WalkGeometry.Reach(floor), Is.GreaterThan(60), "by the floor's size alone the backdrop was in reach");
            Assert.That(reach, Is.LessThan(33), "the backdrop is out of reach");
            Assert.That(reach, Is.GreaterThanOrEqualTo(24), "the walls, a few units outside the floor, are well inside it");
            // outdoors the geometry runs far past the floor: nothing changes
            var village = new Bounds(Vector3.zero, new Vector3(600, 80, 1140));
            var sea = new Bounds(Vector3.zero, new Vector3(4300, 300, 4300));
            Assert.That(WalkGeometry.ReachWithin(WalkGeometry.Reach(village), village, sea), Is.EqualTo(WalkGeometry.Reach(village)));
            // geometry that ends at the floor's own bounds: the least reach
            Assert.That(WalkGeometry.ReachWithin(120, floor, floor), Is.EqualTo(24));
        }

        private static Rect Screen(MapPose pose, Vector3[] points, float aspect)
        {
            var projector = new MapProjector(pose, new Vector2(1000 * aspect, 1000), 4000);
            float left = 9, right = -9, bottom = 9, top = -9;
            foreach (var point in points)
            {
                Assert.That(projector.Project(point, out var at), Is.True);
                left = Mathf.Min(left, at.x / (500 * aspect)); right = Mathf.Max(right, at.x / (500 * aspect));
                bottom = Mathf.Min(bottom, at.y / 500); top = Mathf.Max(top, at.y / 500);
            }
            return Rect.MinMaxRect(left, bottom, right, top);
        }

        [Test]
        public void WallsNeverMakeTheFloorSmallOnTheRoomMap()
        {
            var floor = new[] { new Vector3(0, 0, 0), new Vector3(400, 0, 0), new Vector3(400, 0, 300), new Vector3(0, 0, 300) };
            var window = new Rect(-.9f, -.8f, 1.8f, 1.5f);
            const float aspect = 1.72f;
            float before = -1;
            // walls ever further out, to one side more than the other
            foreach (float margin in new[] { 10f, 40f, 80f, 120f, 200f, 400f, 900f })
            {
                var walls = WalkGeometry.Outline(floor, new Bounds(new Vector3(200 + margin * .5f, 30, 150), new Vector3(400 + margin * 3, 80, 300 + margin * 2)), margin, 50);
                foreach (float yaw in new[] { 0f, 70f, 200f })
                {
                    var pose = MapPose.FrameRoom(floor, walls, new Vector3(200, 0, 150), yaw, 52, 30, aspect, window);
                    var on = Screen(pose, floor, aspect);
                    float fills = Mathf.Max(on.width / window.width, on.height / window.height);
                    Assert.That(fills, Is.GreaterThanOrEqualTo(.68f), $"margin {margin}, yaw {yaw}: the floor fills the free area");
                    Assert.That(on.xMin, Is.GreaterThan(window.xMin - .02f), $"margin {margin}, yaw {yaw}: the floor is inside on the left");
                    Assert.That(on.xMax, Is.LessThan(window.xMax + .02f), $"margin {margin}, yaw {yaw}: inside on the right");
                    Assert.That(on.yMin, Is.GreaterThan(window.yMin - .02f), $"margin {margin}, yaw {yaw}: above the legend");
                    Assert.That(on.yMax, Is.LessThan(window.yMax + .02f), $"margin {margin}, yaw {yaw}: below the title");
                    if (margin <= 10)
                    {
                        // tight walls: all of them are in the frame too
                        var all = Screen(pose, walls, aspect);
                        Assert.That(all.xMin, Is.GreaterThan(window.xMin - .02f)); Assert.That(all.xMax, Is.LessThan(window.xMax + .02f));
                        Assert.That(all.yMin, Is.GreaterThan(window.yMin - .02f)); Assert.That(all.yMax, Is.LessThan(window.yMax + .02f));
                    }
                }
                // the same view with the walls a little further out: the camera moves a little, it does not jump
                var here = MapPose.FrameRoom(floor, walls, new Vector3(200, 0, 150), 30, 52, 30, aspect, window);
                if (before > 0) Assert.That(here.Distance, Is.GreaterThanOrEqualTo(before - 1e-2f), $"margin {margin}: further walls never bring the camera nearer");
                before = here.Distance;
            }
            // far walls all round: the floor at its least size, in the middle of the free area
            var far = WalkGeometry.Outline(floor, null, 2000, 50);
            var centred = Screen(MapPose.FrameRoom(floor, far, new Vector3(200, 0, 150), 0, 52, 30, aspect, window), floor, aspect);
            Assert.That(Mathf.Max(centred.width / window.width, centred.height / window.height), Is.EqualTo(.7f).Within(.03f));
            Assert.That(centred.center.x, Is.EqualTo(window.center.x).Within(.04f));
            Assert.That(centred.center.y, Is.EqualTo(window.center.y).Within(.04f));
        }

        [Test]
        public void TheRoomMapTurnsALongRoomAcrossThePanel()
        {
            // a room three times as deep as it is wide, seen along its length
            var deep = new[] { new Vector3(0, 0, 0), new Vector3(300, 0, 0), new Vector3(300, 0, 900), new Vector3(0, 0, 900) };
            const float aspect = 2f;
            Assert.That(MapPose.YawToFill(deep, 52, aspect, 20), Is.EqualTo(90).Within(2.1f), "turned the short way: a quarter turn to the right from 20");
            Assert.That(MapPose.YawToFill(deep, 52, aspect, -30), Is.EqualTo(-90).Within(2.1f), "and to the left from -30");
            Assert.That(MapPose.YawToFill(deep, 52, aspect, 200), Is.EqualTo(270).Within(2.1f), "the nearer of the two ways round, whatever the heading");
            foreach (float near in new[] { 20f, -30f, 200f, 5f })
            {
                float yaw = MapPose.YawToFill(deep, 52, aspect, near);
                Assert.That(Mathf.Abs(Mathf.DeltaAngle(near, yaw)), Is.LessThanOrEqualTo(92f), $"from {near}: never more than a quarter turn");
                var window = new Rect(-.9f, -.8f, 1.8f, 1.5f);
                float turned = MapPose.Frame(deep, Vector3.zero, yaw, 52, 30, aspect, window).Distance, straight = MapPose.Frame(deep, Vector3.zero, near, 52, 30, aspect, window).Distance;
                Assert.That(turned, Is.LessThan(straight * .75f), $"from {near}: the room is shown much larger");
            }
            // already across the panel, or nearly square: the minimap's heading is kept
            Assert.That(MapPose.YawToFill(deep, 52, aspect, 90), Is.EqualTo(90));
            Assert.That(MapPose.YawToFill(deep, 52, aspect, 84), Is.EqualTo(84), "a few degrees off gain too little to turn for");
            var wide = new[] { new Vector3(0, 0, 0), new Vector3(900, 0, 0), new Vector3(900, 0, 300), new Vector3(0, 0, 300) };
            Assert.That(MapPose.YawToFill(wide, 52, aspect, 0), Is.EqualTo(0));
            Assert.That(MapPose.YawToFill(wide, 52, aspect, 180), Is.EqualTo(180));
            Assert.That(MapPose.YawToFill(new[] { Vector3.zero, Vector3.right }, 52, aspect, 33), Is.EqualTo(33), "nothing to frame: no turn");
            // a room that lies at a slant is turned to its own long side, not to the map's axes
            var slant = new Vector3[4];
            for (int i = 0; i < 4; i++) slant[i] = Quaternion.Euler(0, 35, 0) * deep[i];
            float found = MapPose.YawToFill(slant, 52, aspect, 0);
            Assert.That(Mathf.Abs(Mathf.DeltaAngle(found, 35 + 90)) < 3 || Mathf.Abs(Mathf.DeltaAngle(found, 35 - 90)) < 3, Is.True, $"turned to {found}");
            Assert.That(found, Is.EqualTo(-55).Within(3f), "the nearer way from 0");
        }

        [Test]
        public void TheRoomMapFramesTheWallsAroundTheFloor()
        {
            var hull = new[] { new Vector3(0, 0, 0), new Vector3(400, 0, 0), new Vector3(400, 10, 300), new Vector3(0, 0, 300) };
            // open country: the ground around the floor, as far as the map draws it, and the walls' height
            var open = WalkGeometry.Outline(hull, new Bounds(new Vector3(200, 0, 150), new Vector3(9000, 4000, 9000)), 60, 50);
            Assert.That(open.Length, Is.EqualTo(8));
            var b = new Bounds(open[0], Vector3.zero);
            foreach (var p in open) b.Encapsulate(p);
            Assert.That(b.min.x, Is.EqualTo(-60 * Mathf.Sqrt(.64f)).Within(1f));
            Assert.That(b.max.y, Is.EqualTo(60).Within(1e-3f), "the walls' tops are framed");
            Assert.That(b.min.y, Is.EqualTo(0).Within(1e-3f));
            // a room with tight walls is framed on its walls, with the least margin where the floor reaches past them
            var shell = new Bounds(new Vector3(200, 20, 180), new Vector3(430, 40, 300));
            var tight = WalkGeometry.Outline(hull, shell, 60, 50);
            b = new Bounds(tight[0], Vector3.zero);
            foreach (var p in tight) b.Encapsulate(p);
            Assert.That(b.min.x, Is.EqualTo(shell.min.x).Within(1e-3f), "out to the wall");
            Assert.That(b.max.x, Is.EqualTo(shell.max.x).Within(1e-3f));
            Assert.That(b.max.y, Is.EqualTo(shell.max.y).Within(1e-3f), "up to the wall's top");
            Assert.That(b.min.z, Is.LessThan(-5f), "the floor past the walls keeps a margin");
            foreach (var p in hull) Assert.That(b.Contains(p), Is.True, "the floor is always inside");
            // a painted room: the floor and the least margin
            var flat = WalkGeometry.Outline(hull, null, 0, 0);
            b = new Bounds(flat[0], Vector3.zero);
            foreach (var p in flat) b.Encapsulate(p);
            Assert.That(b.size.y, Is.EqualTo(10).Within(1e-3f));
            Assert.That(b.min.x, Is.InRange(-12f, -8f));
        }

        [Test]
        public void PosesBlendTheShortWayRound()
        {
            var a = new MapPose(Vector3.zero, 350, 56, 100, 30);
            var b = new MapPose(new Vector3(10, 0, 0), 10, 52, 400, 30);
            var mid = MapPose.Lerp(a, b, .5f);
            Assert.That(Mathf.DeltaAngle(mid.Yaw, 0), Is.EqualTo(0).Within(1e-3f));
            Assert.That(mid.Distance, Is.EqualTo(200).Within(1e-2f), "the distance changes by ratio");
            Near(new Vector3(5, 0, 0), mid.Target);
            Assert.That(MapPose.Lerp(a, b, 0).Distance, Is.EqualTo(100));
            Assert.That(MapPose.Lerp(a, b, 1).Pitch, Is.EqualTo(52));
        }

        [Test]
        public void OpeningAndClosingTakeAThirdOfASecond()
        {
            var state = new MapOpenState();
            Assert.That(state.Current, Is.EqualTo(MapOpenState.Phase.Closed));
            Assert.That(state.Active, Is.False);
            Assert.That(MapOpenState.Duration, Is.LessThanOrEqualTo(.35f));
            state.Toggle();
            Assert.That(state.Current, Is.EqualTo(MapOpenState.Phase.Opening));
            Assert.That(state.HoldsGame, Is.True, "the game is held from the press");
            state.Advance(MapOpenState.Duration / 2);
            Assert.That(state.Progress, Is.EqualTo(.5f).Within(1e-4f));
            Assert.That(state.Eased, Is.EqualTo(.5f).Within(1e-4f));
            state.Advance(MapOpenState.Duration);
            Assert.That(state.Current, Is.EqualTo(MapOpenState.Phase.Open));
            Assert.That(state.Progress, Is.EqualTo(1));
            state.Advance(5);
            Assert.That(state.Current, Is.EqualTo(MapOpenState.Phase.Open));
            state.Toggle();
            Assert.That(state.Current, Is.EqualTo(MapOpenState.Phase.Closing));
            Assert.That(state.HoldsGame, Is.False, "the game runs again as the map shrinks");
            Assert.That(state.Active, Is.True, "but the keys stay the map's until it is shut");
            state.Advance(MapOpenState.Duration * .25f);
            state.Toggle();
            Assert.That(state.Current, Is.EqualTo(MapOpenState.Phase.Opening), "pressed again half way: it grows back from where it is");
            Assert.That(state.Progress, Is.EqualTo(.75f).Within(1e-4f));
            state.Close();
            state.Advance(MapOpenState.Duration);
            Assert.That(state.Current, Is.EqualTo(MapOpenState.Phase.Closed));
            Assert.That(state.Progress, Is.EqualTo(0));
            state.Open(); state.Reset();
            Assert.That(state.Active, Is.False);
        }

        [Test]
        public void TheEaseStartsAndEndsAtRest()
        {
            Assert.That(MapOpenState.Ease(0), Is.EqualTo(0));
            Assert.That(MapOpenState.Ease(1), Is.EqualTo(1));
            Assert.That(MapOpenState.Ease(.01f), Is.LessThan(.001f));
            Assert.That(MapOpenState.Ease(.99f), Is.GreaterThan(.999f));
            float last = 0;
            for (int i = 1; i <= 100; i++)
            {
                float e = MapOpenState.Ease(i / 100f);
                Assert.That(e, Is.GreaterThanOrEqualTo(last));
                last = e;
            }
        }

        [Test]
        public void TheMapPausesOnlyWhenNobodyElseHas()
        {
            var claim = new MapPauseClaim();
            Assert.That(claim.Update(true, false, false), Is.EqualTo(MapPauseClaim.Action.Pause));
            Assert.That(claim.Mine, Is.True);
            Assert.That(claim.Update(true, false, true), Is.EqualTo(MapPauseClaim.Action.None), "its own pause is not taken twice");
            Assert.That(claim.Update(false, false, true), Is.EqualTo(MapPauseClaim.Action.Resume));
            Assert.That(claim.Mine, Is.False);
            Assert.That(claim.Update(false, false, false), Is.EqualTo(MapPauseClaim.Action.None));
        }

        [Test]
        public void APauseThatWasAlreadyThereIsLeftAlone()
        {
            var claim = new MapPauseClaim();
            Assert.That(claim.Update(true, false, true), Is.EqualTo(MapPauseClaim.Action.None), "the developer overlay holds the game");
            Assert.That(claim.Mine, Is.False);
            Assert.That(claim.Update(false, false, true), Is.EqualTo(MapPauseClaim.Action.None), "closing the map does not resume it");
            Assert.That(claim.Update(true, false, false), Is.EqualTo(MapPauseClaim.Action.Pause), "next time nobody holds it");
        }

        [Test]
        public void TheEscMenuOwnsThePauseWhileItIsUp()
        {
            var claim = new MapPauseClaim();
            Assert.That(claim.Update(true, true, false), Is.EqualTo(MapPauseClaim.Action.None), "the menu is up: the map asks for nothing");
            claim = new MapPauseClaim();
            claim.Update(true, false, false);
            // the menu opens over the room map (which shuts): the map must not resume under the menu
            Assert.That(claim.Update(false, true, true), Is.EqualTo(MapPauseClaim.Action.None));
            Assert.That(claim.Mine, Is.True);
            Assert.That(claim.Update(false, true, true), Is.EqualTo(MapPauseClaim.Action.None));
            // the menu closed (and resumed): the map lets go of its own request
            Assert.That(claim.Update(false, false, false), Is.EqualTo(MapPauseClaim.Action.Resume));
            Assert.That(claim.Mine, Is.False);
        }

        // ---- settings and the key ---------------------------------------------------------------------------------

        [Test]
        public void MIsTheMapsKeyAndNeverReachesTheGame()
        {
            Assert.That(MapView.OpenKeyName, Is.EqualTo("M"));
            Assert.That(MapView.OpenKeyScan, Is.EqualTo(0x32), "the key the game would see as DIK_M");
            Assert.That(MapView.OpenKeyIsOurs, Is.True, "GameInput keeps it from the game");
        }

        [Test]
        public void SettingsDefaultOnAndTakeARunsOverrides()
        {
            var settings = new MapSettings();
            Assert.That(settings.Enabled && settings.HeadingUp && settings.Markers, Is.True);
            Assert.That(settings.Size, Is.EqualTo(MapSettings.DefaultSize));
            var args = new Dictionary<string, string>
            {
                ["minimap"] = "off", ["minimap-size"] = "9999", ["minimap-opacity"] = "0.5", ["minimap-rotation"] = "fixed", ["minimap-markers"] = "off"
            };
            var run = settings.WithOverrides(name => args.TryGetValue(name, out var value) ? value : null);
            Assert.That(run.Enabled, Is.False);
            Assert.That(run.Size, Is.EqualTo(MapSettings.MaxSize), "clamped");
            Assert.That(run.Opacity, Is.EqualTo(.5f));
            Assert.That(run.HeadingUp, Is.False);
            Assert.That(run.Markers, Is.False);
            Assert.That(settings.Enabled, Is.True, "the saved settings are not touched");
            var same = settings.WithOverrides(_ => null);
            Assert.That(same.Enabled && same.HeadingUp && same.Markers, Is.True);
            var broken = new MapSettings { Size = float.NaN, Opacity = -3 };
            broken.Clamp();
            Assert.That(broken.Size, Is.EqualTo(MapSettings.DefaultSize));
            Assert.That(broken.Opacity, Is.EqualTo(.35f));
        }

        // ---- which of the room's materials the map draws (the owner's holes in Besaid Village) -----------------------

        private static Material World(string extras, bool layers = false)
        {
            var parsed = GltfExtras.Parse("{\"materials\":[{\"extras\":" + extras + "}]}");
            return ClassicMaterials.Apply(parsed.Materials[0], null, 100000000L, false, layers);
        }

        private const string Over = "\"blend\":{\"src\":\"SRC_ALPHA\",\"dst\":\"INV_SRC_ALPHA\",\"op\":\"ADD\"}";

        [Test]
        public void ABlendedSurfaceThatWritesDepthIsDrawnAsALayer()
        {
            // Besaid Village's ground mix, plaza emblem and hut planks: source alpha over the picture, depth written
            var ground = World("{\"ffx_effect\":\"PhyreDefaultLitShader.fx#1\",\"ffx_passes\":[{\"pass\":\"TransparentNoMSAA\"," + Over + ",\"depth_write\":true,\"depth_test\":true,\"cull\":\"FRONT\"}]}");
            var solid = World("{\"ffx_effect\":\"PhyreDefaultLitShader.fx#2\",\"ffx_passes\":[{\"pass\":\"OpaqueNoMSAA\",\"depth_write\":true,\"depth_test\":true,\"cull\":\"FRONT\"}]}");
            var water = World("{\"ffx_effect\":\"PhyreWaterShader.fx#3\",\"ffx_passes\":[{\"pass\":\"TransparentNoMSAA\"," + Over + ",\"depth_write\":false,\"cull\":\"NONE\"}]}");
            try
            {
                Assert.That(MapSurfaces.Of(ground), Is.EqualTo(SurfaceKind.Layer), "the holes: these were left out");
                Assert.That(MapSurfaces.Of(solid), Is.EqualTo(SurfaceKind.Solid));
                Assert.That(MapSurfaces.Of(water), Is.EqualTo(SurfaceKind.Solid), "the water is drawn whole, whatever its blend");
                Assert.That(ground.renderQueue, Is.GreaterThan(solid.renderQueue), "the layers keep the game's order, after the solid parts");
            }
            finally { Object.DestroyImmediate(ground); Object.DestroyImmediate(solid); Object.DestroyImmediate(water); }
        }

        [Test]
        public void GlowsShaftsAndPaintedLayersStayOut()
        {
            // no depth written: a film over the scene (9 of the game's rooms have such layers)
            var film = World("{\"ffx_effect\":\"PhyreDefaultLitShader.fx#4\",\"ffx_passes\":[{\"pass\":\"TransparentNoMSAA\"," + Over + ",\"depth_write\":false,\"cull\":\"FRONT\"}]}");
            var painted = World("{\"ffx_effect\":\"PS3Data/Shaders/PhyrePrerenderedShader.fx#00\"}", true);
            try
            {
                Assert.That(MapSurfaces.Of(film), Is.EqualTo(SurfaceKind.None));
                Assert.That(MapSurfaces.Of(painted), Is.EqualTo(SurfaceKind.None), "the 2D rooms' painted layers are not the map's");
            }
            finally { Object.DestroyImmediate(film); Object.DestroyImmediate(painted); }
            Assert.That(MapSurfaces.Of(BlendMode.SrcAlpha, BlendMode.One, BlendOp.Add, true), Is.EqualTo(SurfaceKind.None), "added light");
            Assert.That(MapSurfaces.Of(BlendMode.One, BlendMode.One, BlendOp.Add, true), Is.EqualTo(SurfaceKind.None), "added light");
            Assert.That(MapSurfaces.Of(BlendMode.SrcAlpha, BlendMode.OneMinusSrcAlpha, BlendOp.ReverseSubtract, true), Is.EqualTo(SurfaceKind.None), "a subtracted shadow");
            Assert.That(MapSurfaces.Of(BlendMode.DstColor, BlendMode.Zero, BlendOp.Add, true), Is.EqualTo(SurfaceKind.Solid), "no blend with what is behind");
            Assert.That(MapSurfaces.Of(BlendMode.One, BlendMode.OneMinusSrcAlpha, BlendOp.Add, true), Is.EqualTo(SurfaceKind.Layer), "the same blend, premultiplied");
        }

        [Test]
        public void AFaintLayerDrawsNothingAndASurfaceKeepsItsSoftEdge()
        {
            // measured in the game's rooms: the lodge's light shaft reaches alpha .31, its window light on the floor
            // .47, the shadow layers .25 and .5; a real surface reaches 1
            Assert.That(MapSurfaces.Cover(.31f), Is.EqualTo(0));
            Assert.That(MapSurfaces.Cover(.47f), Is.EqualTo(0));
            Assert.That(MapSurfaces.Cover(.5f), Is.EqualTo(0));
            Assert.That(MapSurfaces.Cover(1), Is.EqualTo(1));
            Assert.That(MapSurfaces.Cover(.9f), Is.EqualTo(1), "nearly opaque is drawn whole: no ground showing through a surface");
            Assert.That(MapSurfaces.Cover(.7f), Is.EqualTo(.5f).Within(1e-4f), "the edge of a ground mix stays soft");
            for (float a = 0; a < 1; a += .05f) Assert.That(MapSurfaces.Cover(a + .05f), Is.GreaterThanOrEqualTo(MapSurfaces.Cover(a)));
        }

        [Test]
        public void ATwoSidedRoofIsCutOverTheFloorAndKeptBesideIt()
        {
            // the huts of Besaid Village: two-sided roof panels 3 to 5.5 m up, 1 m and more from the path
            Assert.That(MapSurfaces.Opened(40, 10, 22), Is.False, "a hut's roof beside the path stays whole");
            Assert.That(MapSurfaces.Opened(55, 60, 22), Is.False);
            // the lodge's hangings and anything else over the walkable floor are cut above head height, as before
            Assert.That(MapSurfaces.Opened(40, 0, 22), Is.True, "over the floor");
            Assert.That(MapSurfaces.Opened(40, 3, 22), Is.True, "over its very edge");
            Assert.That(MapSurfaces.Opened(15, 0, 22), Is.False, "below head height nothing is cut");
            // a room without a floor field has no distance (0 everywhere): the cut applies to all of it
            Assert.That(MapSurfaces.Opened(40, 0, 22, MapSurfaces.OpenMargin), Is.True);
        }

        [Test]
        public void AFlatDarkOrAlphaShapedTextureIsAFilmAndAPaintedOneIsNot()
        {
            // the lodge's shadows on its floor (bsvr02): a 32 x 32 texture of one dark colour, vertex alpha up to 1
            Assert.That(MapSurfaces.Film(.09f, 0, 0), Is.True);
            // a blob of light or shade: one colour, its shape in the alpha channel
            Assert.That(MapSurfaces.Film(.92f, 0, .78f), Is.True);
            Assert.That(MapSurfaces.Film(1, 0, .85f), Is.True);
            // a pale flat texture with a flat alpha is a surface painted by its vertex colours (snow, sand)
            Assert.That(MapSurfaces.Film(.85f, 0, 0), Is.False);
            Assert.That(MapSurfaces.Film(.54f, .03f, 0), Is.False);
            // Besaid Village's ground, emblem and planks are painted textures; so is the grass tuft cut by its alpha
            Assert.That(MapSurfaces.Film(.31f, .6f, 0), Is.False);
            Assert.That(MapSurfaces.Film(.22f, .5f, 1), Is.False);
            // a dark painted texture is still a surface
            Assert.That(MapSurfaces.Film(.1f, .4f, 0), Is.False);
        }

        [Test]
        public void ARouteCrossesOnlyOpenFloor()
        {
            var data = MapData.Parse(Json, 70)!;
            Vector3 from = MapData.World(80, 0, 10), to = MapData.World(10, 0, 90);
            var way = MapRoute.Find(data.Walk!, from, to);
            Assert.That(way.Count, Is.EqualTo(2), "the two open triangles' shared edge, then the goal");
            Near(MapData.World(50, 0, 50), way[0]);
            Near(to, way[1]);
            // the strip beyond x = 100 is closed to the player: nothing leads into it, and nothing out of it
            var inside = MapRoute.Find(data.Walk!, from, MapData.World(90, 0, 60));
            Assert.That(inside.Count, Is.EqualTo(1), "the same triangle: straight to the goal");
            var none = new WalkMesh { Vertices = data.Walk!.Vertices, Triangles = new[] { 0, 1, 2, -1, -1, -1, 0, 0, 2, 3, -1, -1, -1, 0 } };
            Assert.That(MapRoute.Find(none, from, to), Is.Empty, "two triangles that are not neighbours");
        }

        // ---- opened vs closed chests (lane B58) -------------------------------------------------------------------

        [TestCase("f002", 0u, MarkerKind.Chest)]
        [TestCase("f002", MapMarkers.ChestClosedMotion, MarkerKind.Chest)]
        [TestCase("f002", MapMarkers.ChestOpenedMotion, MarkerKind.OpenedChest)]
        [TestCase("f002", MapMarkers.ChestOpenMotion, MarkerKind.OpenedChest)]
        [TestCase("f002", MapMarkers.ChestChocoboOpenMotion, MarkerKind.OpenedChest)]
        [TestCase("f170", 0u, MarkerKind.Chest)]
        [TestCase("f170", MapMarkers.ChestClosedMotion, MarkerKind.Chest)]
        [TestCase("f170", MapMarkers.ChestOpenedMotion, MarkerKind.OpenedChest)]
        [TestCase("f170", MapMarkers.ChestOpenMotion, MarkerKind.OpenedChest)]
        [TestCase("f001", MapMarkers.ChestOpenedMotion, MarkerKind.SaveSphere)]
        [TestCase("f069", MapMarkers.ChestOpenedMotion, MarkerKind.None)]
        public void ChestsChooseClosedOrOpenedIconFromTheirMotion(string model, uint motion, MarkerKind expected) =>
            Assert.That(MapMarkers.Classify(5, model, false, motion), Is.EqualTo(expected));

        [Test]
        public void OpenedChestsUseTheHollowVariantDimmerColourAndDoNotPinToTheRim()
        {
            Assert.That(MapMarkers.Shape(MarkerKind.OpenedChest), Is.EqualTo(MapMarkers.Shape(MarkerKind.Chest)), "same chest SDF shape");
            Assert.That(MapMarkers.Variant(MarkerKind.Chest), Is.EqualTo(0f), "closed chest stays solid");
            Assert.That(MapMarkers.Variant(MarkerKind.OpenedChest), Is.EqualTo(1f), "opened chest takes the hollow outline variant");
            var closed = MapMarkers.Colour(MarkerKind.Chest);
            var opened = MapMarkers.Colour(MarkerKind.OpenedChest);
            Assert.That(closed, Is.EqualTo(new Color32(240, 176, 74, 255)), "closed chest colour stays unchanged");
            int closedLuma = closed.r * 299 + closed.g * 587 + closed.b * 114;
            int openedLuma = opened.r * 299 + opened.g * 587 + opened.b * 114;
            Assert.That(openedLuma, Is.LessThan(closedLuma), "opened chest is dimmer than a closed one");
            Assert.That(opened.a, Is.LessThan(closed.a), "opened chest is also softer in alpha");
            var closedMarker = MapMarker.Of(MarkerKind.Chest, Vector3.zero);
            var openedMarker = MapMarker.Of(MarkerKind.OpenedChest, Vector3.zero);
            Assert.That(closedMarker.Pinned, Is.True);
            Assert.That(openedMarker.Pinned, Is.False, "opened chests no longer pin to the minimap rim");
            Assert.That(openedMarker.Layer, Is.EqualTo(closedMarker.Layer), "still spreads clear of other things");
            Assert.That(MapMarkers.Reach(MarkerKind.OpenedChest), Is.EqualTo(MapMarkers.Reach(MarkerKind.Chest)));
            using var mesh = new MarkerMesh();
            mesh.Clear();
            mesh.Add(Vector2.zero, Vector2.up, MapMarkers.Shape(MarkerKind.Chest), 5, closed, MapMarkers.Variant(MarkerKind.Chest));
            int sigClosed = mesh.Signature;
            mesh.Clear();
            mesh.Add(Vector2.zero, Vector2.up, MapMarkers.Shape(MarkerKind.OpenedChest), 5, opened, MapMarkers.Variant(MarkerKind.OpenedChest));
            int sigOpened = mesh.Signature;
            Assert.That(sigOpened, Is.Not.EqualTo(sigClosed), "opening a chest changes the marker mesh signature so the map redraws");
        }

        // ---- Kilika geometry, Remastered MossMap surfaces and sky parts (lane B96) --------------------------------

        [Test]
        public void RemasteredMossMapSurfacesAreDrawnAsSolids()
        {
            var mossShader = Resources.Load<Shader>("FloraMossMap");
            Assert.That(mossShader, Is.Not.Null, "FloraMossMap shader must be present");
            var classic = World("{\"ffx_effect\":\"PhyreDefaultLitShader.fx#2\",\"ffx_passes\":[{\"pass\":\"OpaqueNoMSAA\",\"depth_write\":true,\"depth_test\":true,\"cull\":\"FRONT\"}]}");
            var moss = new Material(mossShader);
            try
            {
                moss.CopyPropertiesFromMaterial(classic);
                Assert.That(MapSurfaces.Of(moss), Is.EqualTo(SurfaceKind.Solid), "Remastered FloraMossMap opaque docks, walkways, stairs and buildings stay solid");
            }
            finally
            {
                Object.DestroyImmediate(moss);
                Object.DestroyImmediate(classic);
            }
        }

        [Test]
        public void StiltedWalkwaysAndRoofsFollowTheClipRules()
        {
            // Kilika's wooden docks sit on stilts 10-35 units below the walkable floor; never cut.
            float reach = WalkGeometry.Reach(new Bounds(Vector3.zero, new Vector3(256.8f, 14.8f, 271.2f)));
            Assert.That(reach, Is.GreaterThan(110f), "medium outdoor rooms like Kilika's ruined square reach the adjacent buildings");
            Assert.That(MapSurfaces.Kept(height: -20f, away: 5f, reach: reach, topHeight: 70f, twoSided: false, cutHeight: 22f), Is.True, "stilts under a walkway stay visible");
            Assert.That(MapSurfaces.Kept(height: -20f, away: 0f, reach: reach, topHeight: 70f, twoSided: true, cutHeight: 22f), Is.True, "two-sided struts below floor stay visible");
            // Roofs over the player are cut; a hut's roof beside the path is kept.
            Assert.That(MapSurfaces.Kept(height: 40f, away: 0f, reach: reach, topHeight: 70f, twoSided: true, cutHeight: 22f), Is.False, "roof over the walkable path is cut");
            Assert.That(MapSurfaces.Kept(height: 40f, away: 20f, reach: reach, topHeight: 70f, twoSided: true, cutHeight: 22f), Is.True, "hut roof beside the path stays whole");
            // Beyond reach or above the vertical cap is cut.
            Assert.That(MapSurfaces.Kept(height: 0f, away: reach + 1f, reach: reach, topHeight: 70f, twoSided: false, cutHeight: 22f), Is.False);
            Assert.That(MapSurfaces.Kept(height: 75f, away: 20f, reach: reach, topHeight: 70f, twoSided: false, cutHeight: 22f), Is.False);
        }

        [Test]
        public void SkyPartsAreNeverDrawnAndNeverWidenTheRoomShell()
        {
            Assert.That(MapSurfaces.IsSky(1), Is.True);
            Assert.That(MapSurfaces.IsSky(0), Is.False);
            Assert.That(MapSurfaces.IsSky(null), Is.False);

            var mossShader = Resources.Load<Shader>("FloraMossMap");
            var dockMat = new Material(mossShader);
            var skyMat = World("{\"ffx_effect\":\"PhyreDefaultLitShader.fx#2\",\"ffx_passes\":[{\"pass\":\"OpaqueNoMSAA\",\"depth_write\":true,\"depth_test\":true,\"cull\":\"FRONT\"}]}");
            var dockGo = new GameObject("dock");
            var skyGo = new GameObject("sky");
            var dockMesh = new Mesh();
            dockMesh.SetVertices(new[] { new Vector3(0, 0, 0), new Vector3(20, 0, 0), new Vector3(0, 0, 20) });
            dockMesh.SetIndices(new[] { 0, 1, 2 }, MeshTopology.Triangles, 0);
            dockMesh.RecalculateBounds();
            var skyMesh = new Mesh();
            skyMesh.SetVertices(new[] { new Vector3(-6000, -300, -6000), new Vector3(6000, 800, 0), new Vector3(0, 800, 6000) });
            skyMesh.SetIndices(new[] { 0, 1, 2 }, MeshTopology.Triangles, 0);
            skyMesh.RecalculateBounds();
            try
            {
                dockMat.SetFloat("_DstBlend", 0);
                dockMat.SetFloat("_ZWrite", 1);
                dockGo.AddComponent<MeshFilter>().sharedMesh = dockMesh;
                var dockRenderer = dockGo.AddComponent<MeshRenderer>();
                dockRenderer.sharedMaterial = dockMat;

                skyGo.AddComponent<MeshFilter>().sharedMesh = skyMesh;
                var skyRenderer = skyGo.AddComponent<MeshRenderer>();
                skyRenderer.sharedMaterial = skyMat;

                using var renderer = new MapRenderer();
                renderer.SetRoom(new Renderer[] { skyRenderer, dockRenderer }, new long?[] { 1, 0 });
                Assert.That(renderer.RoomParts, Is.EqualTo(1), "only the dock is accepted; the DobjKind == 1 sky dome is skipped");
                Assert.That(renderer.RoomShell.HasValue, Is.True);
                Assert.That(renderer.RoomShell!.Value.size.x, Is.LessThan(100f), "sky dome bounds must not stretch RoomShell");

                // Unmarked sky renderers (e.g. bsil05 cloud dome from StateView3D.SkyRenderers) are matched by reference.
                Assert.That(MapView.IsSkyRenderer(new Renderer[] { skyRenderer }, skyRenderer), Is.True);
                Assert.That(MapView.IsSkyRenderer(new Renderer[] { skyRenderer }, dockRenderer), Is.False);
                Assert.That(MapView.IsSkyRenderer(null, dockRenderer), Is.False);
            }
            finally
            {
                Object.DestroyImmediate(dockGo);
                Object.DestroyImmediate(skyGo);
                Object.DestroyImmediate(dockMesh);
                Object.DestroyImmediate(skyMesh);
                Object.DestroyImmediate(dockMat);
                Object.DestroyImmediate(skyMat);
            }
        }

        [Test]
        public void FarClassWaterPlanesDrawWithoutWideningRoomShell()
        {
            var dockMat = World("{\"ffx_effect\":\"PhyreDefaultLitShader.fx#2\",\"ffx_passes\":[{\"pass\":\"OpaqueNoMSAA\",\"depth_write\":true,\"depth_test\":true,\"cull\":\"FRONT\"}]}");
            var seaMat = World("{\"ffx_effect\":\"PhyreWaterShader.fx#0\"}");
            var dockGo = new GameObject("deck");
            var seaGo = new GameObject("sea");
            var dockMesh = new Mesh();
            dockMesh.SetVertices(new[] { new Vector3(0, 0, 0), new Vector3(30, 0, 0), new Vector3(0, 0, 30) });
            dockMesh.SetIndices(new[] { 0, 1, 2 }, MeshTopology.Triangles, 0);
            dockMesh.RecalculateBounds();
            var seaMesh = new Mesh();
            seaMesh.SetVertices(new[] { new Vector3(-8000, -10, -8000), new Vector3(8000, -10, 0), new Vector3(0, -10, 8000) });
            seaMesh.SetIndices(new[] { 0, 1, 2 }, MeshTopology.Triangles, 0);
            seaMesh.RecalculateBounds();
            try
            {
                Assert.That(MapSurfaces.IsWater(seaMat), Is.True);
                Assert.That(MapSurfaces.IsWater(dockMat), Is.False);
                dockGo.AddComponent<MeshFilter>().sharedMesh = dockMesh;
                var dockRenderer = dockGo.AddComponent<MeshRenderer>();
                dockRenderer.sharedMaterial = dockMat;
                seaGo.AddComponent<MeshFilter>().sharedMesh = seaMesh;
                var seaRenderer = seaGo.AddComponent<MeshRenderer>();
                seaRenderer.sharedMaterial = seaMat;

                using var renderer = new MapRenderer();
                renderer.SetRoom(new Renderer[] { seaRenderer, dockRenderer }, new long?[] { 1, 0 });
                Assert.That(renderer.RoomParts, Is.EqualTo(2), "far-class water plane (slik02/bsil07 sea) still draws as water");
                Assert.That(renderer.RoomShell.HasValue, Is.True);
                Assert.That(renderer.RoomShell!.Value.size.x, Is.LessThan(100f), "far-class sea bounds must not stretch RoomShell");
            }
            finally
            {
                Object.DestroyImmediate(dockGo);
                Object.DestroyImmediate(seaGo);
                Object.DestroyImmediate(dockMesh);
                Object.DestroyImmediate(seaMesh);
                Object.DestroyImmediate(dockMat);
                Object.DestroyImmediate(seaMat);
            }
        }

        // ---- room number display and setting (lane B96) -----------------------------------------------------------

        [Test]
        public void RoomNumberTextFormatsMapAndShortLevel()
        {
            Assert.That(MapData.ShortLevel("/map/ptkl/ptkl10/"), Is.EqualTo("ptkl10"));
            Assert.That(MapData.ShortLevel("/map/klyt/klyt00/"), Is.EqualTo("klyt00"));
            Assert.That(MapData.ShortLevel("ptkl01"), Is.EqualTo("ptkl01"));
            Assert.That(MapData.ShortLevel(""), Is.EqualTo(""));
            Assert.That(MapData.ShortLevel(null), Is.EqualTo(""));

            Assert.That(MapView.RoomNumberText(53, "/map/ptkl/ptkl10/"), Is.EqualTo("Map 53 · ptkl10"));
            Assert.That(MapView.RoomNumberText(43, "/map/ptkl/ptkl01/"), Is.EqualTo("Map 43 · ptkl01"));
            Assert.That(MapView.RoomNumberText(18, "/map/klyt/klyt00/"), Is.EqualTo("Map 18 · klyt00"));
            Assert.That(MapView.RoomNumberText(53, ""), Is.EqualTo("Map 53"));
            Assert.That(MapView.RoomNumberText(-1, "/map/ptkl/ptkl10/"), Is.EqualTo(""));
        }

        [Test]
        public void RoomNumberSettingDefaultsToDevToolsAndTakesOverrides()
        {
            var settings = new MapSettings();
            Assert.That(settings.RoomNumber, Is.EqualTo(-1), "default follows F12 dev tools availability");
            Assert.That(settings.ShowsRoomNumber(devTools: true), Is.True, "on by default when F12 dev tools are available");
            Assert.That(settings.ShowsRoomNumber(devTools: false), Is.False, "off by default for release players");

            settings.RoomNumber = 1;
            Assert.That(settings.ShowsRoomNumber(devTools: false), Is.True, "release player can opt in");
            settings.RoomNumber = 0;
            Assert.That(settings.ShowsRoomNumber(devTools: true), Is.False, "dev can turn it off");

            var onArgs = new Dictionary<string, string> { ["minimap-room-number"] = "on" };
            var offArgs = new Dictionary<string, string> { ["minimap-room-number"] = "off" };
            Assert.That(settings.WithOverrides(k => onArgs.TryGetValue(k, out var v) ? v : null).ShowsRoomNumber(false), Is.True);
            settings.RoomNumber = 1;
            Assert.That(settings.WithOverrides(k => offArgs.TryGetValue(k, out var v) ? v : null).ShowsRoomNumber(true), Is.False);

            var broken = new MapSettings { RoomNumber = 99 };
            broken.Clamp();
            Assert.That(broken.RoomNumber, Is.EqualTo(1));
            broken.RoomNumber = -99;
            broken.Clamp();
            Assert.That(broken.RoomNumber, Is.EqualTo(-1));

            // Upgrade compatibility: older settings.json without RoomNumber keeps default -1.
            var upgraded = new UserSettings();
            JsonUtility.FromJsonOverwrite("{\"Minimap\":{\"Enabled\":true}}", upgraded);
            Assert.That(upgraded.Minimap.RoomNumber, Is.EqualTo(-1));
            Assert.That(upgraded.Minimap.ShowsRoomNumber(devTools: true), Is.True);
            Assert.That(upgraded.Minimap.ShowsRoomNumber(devTools: false), Is.False);
        }

        [Test]
        public void RoomTitleClearsBadgeAndShrinksAtNarrowAspects()
        {
            // 16:9 (1280x720 -> room 1087x632), 4:3 (960x720 -> room 848x632), and 4:3 at 130% UI scale (738x554 -> room 626x466).
            foreach (var panel in new[] { new Vector2(1087f, 632f), new Vector2(848f, 632f), new Vector2(626f, 466f) })
            {
                float maxW = MapView.HeadMaxWidth(panel.x);
                var head = MapView.HeadBox(panel, new Vector2(maxW, 56f));
                var corner = MapView.CornerBox(panel);
                Assert.That(head.Overlaps(corner), Is.False, $"title block must clear the GAME HELD badge/compass at panel {panel}");
                Assert.That(corner.xMin - head.xMax, Is.GreaterThanOrEqualTo(12f), $"title block keeps a clean gap from the badge at panel {panel}");
            }

            string uss = System.IO.File.ReadAllText("Assets/FFXU/Runtime/Map/Resources/ffxu-map.uss");
            Assert.That(uss, Does.Contain(".map-title-row { flex-direction: row; align-items: flex-end; margin: 2px 0 0 0; min-width: 0; max-width: 100%; }"));
            Assert.That(uss, Does.Contain("flex-shrink: 1; min-width: 0; overflow: hidden; text-overflow: ellipsis; white-space: nowrap;"));
            Assert.That(uss, Does.Contain("white-space: nowrap; flex-shrink: 0;"));
        }

        // ---- room map blurred backdrop (lane B96) -----------------------------------------------------------------

        [Test]
        public void RoomMapBackdropMatchesEscMenuModesAndFadesWithOpening()
        {
            Assert.That(MapBackdrop.EffectiveMode(FFXU.Runtime.Looks.MenuBackground.Glass, glassSupported: true, blurSupported: true),
                Is.EqualTo(FFXU.Runtime.Looks.MenuBackground.Glass));
            Assert.That(MapBackdrop.EffectiveMode(FFXU.Runtime.Looks.MenuBackground.Glass, glassSupported: false, blurSupported: true),
                Is.EqualTo(FFXU.Runtime.Looks.MenuBackground.Blur));
            Assert.That(MapBackdrop.EffectiveMode(FFXU.Runtime.Looks.MenuBackground.Glass, glassSupported: false, blurSupported: false),
                Is.EqualTo(FFXU.Runtime.Looks.MenuBackground.Dim));
            Assert.That(MapBackdrop.EffectiveMode(FFXU.Runtime.Looks.MenuBackground.Blur, glassSupported: true, blurSupported: true),
                Is.EqualTo(FFXU.Runtime.Looks.MenuBackground.Blur));
            Assert.That(MapBackdrop.EffectiveMode(FFXU.Runtime.Looks.MenuBackground.Dim, glassSupported: true, blurSupported: true),
                Is.EqualTo(FFXU.Runtime.Looks.MenuBackground.Dim));

            // Closed (or minimap only): zero dim, zero blur.
            Assert.That(MapBackdrop.DimAlpha(0f, FFXU.Runtime.Looks.MenuBackground.Glass), Is.EqualTo(0f));
            Assert.That(MapBackdrop.DimAlpha(0.5f, FFXU.Runtime.Looks.MenuBackground.Glass),
                Is.EqualTo(FFXU.Runtime.UI.PcMenuBackdrop.GlassDim * 0.5f).Within(1e-4f));
            Assert.That(MapBackdrop.DimAlpha(1f, FFXU.Runtime.Looks.MenuBackground.Glass),
                Is.EqualTo(FFXU.Runtime.UI.PcMenuBackdrop.GlassDim).Within(1e-4f));
            Assert.That(MapBackdrop.DimAlpha(1f, FFXU.Runtime.Looks.MenuBackground.Blur),
                Is.EqualTo(FFXU.Runtime.UI.PcMenuBackdrop.PlainDim).Within(1e-4f));
            Assert.That(MapBackdrop.DimAlpha(1f, FFXU.Runtime.Looks.MenuBackground.Dim),
                Is.EqualTo(MapBackdrop.FallbackDim).Within(1e-4f));

            // Plain blur fades smoothly while keeping PyramidRadius constant so render graph doesn't churn.
            var midBlur = MapBackdrop.PlainBlurFor(0.5f);
            var fullBlur = MapBackdrop.PlainBlurFor(1f);
            Assert.That(midBlur.MaxRadius, Is.EqualTo(fullBlur.MaxRadius * 0.5f).Within(1e-4f));
            Assert.That(midBlur.PyramidRadius, Is.EqualTo(fullBlur.PyramidRadius).Within(1e-4f));

            // Glass look matches PcMenuBackdrop's steady-open tint and lift.
            var baseLook = FFXU.Runtime.Looks.CausticGlassLook.Default;
            var styled = MapBackdrop.GlassLookFor(baseLook);
            float lift = FFXU.Runtime.UI.PcMenuBackdrop.GlassLift(1f);
            Assert.That(styled.Blur.Tint.g, Is.EqualTo(baseLook.Blur.Tint.g * new Color(0.62f, 0.70f, 0.71f).linear.g * lift).Within(1e-4f));

            int passesBefore = FFXU.Runtime.Looks.LookPasses.Count;
            using var backdrop = new MapBackdrop();
            Assert.That(backdrop.Sync(0f, blockedByMenu: false), Is.EqualTo(0f));
            Assert.That(backdrop.Active, Is.False, "closed / minimap keeps blur pass off");
            float openDim = backdrop.Sync(1f, blockedByMenu: false);
            Assert.That(openDim, Is.GreaterThan(0f));
            Assert.That(backdrop.Strength, Is.EqualTo(1f));
            backdrop.Off();
            Assert.That(backdrop.Strength, Is.EqualTo(0f));
            Assert.That(backdrop.Active, Is.False);
            Assert.That(backdrop.Sync(1f, blockedByMenu: true), Is.EqualTo(0f));
            Assert.That(backdrop.Active, Is.False, "menu active cuts the room map's backdrop off");
            Assert.That(FFXU.Runtime.Looks.LookPasses.Count, Is.EqualTo(passesBefore));

            // Easing-out menu backdrop glass is cut cleanly so two blurs never stack;
            // starting a menu backdrop synchronously cuts an open room map backdrop too.
            var menuRoot = new UnityEngine.UIElements.VisualElement();
            var menuBackdrop = new FFXU.Runtime.UI.PcMenuBackdrop(menuRoot);
            try
            {
                menuBackdrop.EaseOutForTest(0.6f);
                Assert.That(menuBackdrop.GlassFade, Is.GreaterThan(0f));
                FFXU.Runtime.UI.PcMenuBackdrop.CutEasingGlass();
                Assert.That(menuBackdrop.GlassFade, Is.EqualTo(0f));

                Assert.That(backdrop.Sync(1f, blockedByMenu: false), Is.GreaterThan(0f));
                Assert.That(backdrop.Strength, Is.EqualTo(1f));
                menuBackdrop.Start();
                Assert.That(backdrop.Strength, Is.EqualTo(0f), "starting a menu backdrop cuts the room map backdrop immediately");
                Assert.That(backdrop.Active, Is.False);
                menuBackdrop.StopImmediate();
            }
            finally { menuBackdrop.Dispose(); }
        }

        // ---- destination arrow and complete legend (lane B183) ----------------------------------------------------

        [Test]
        public void DestinationMarkerUsesRedDartPinnedAboveExits()
        {
            var col = MapMarkers.Colour(MarkerKind.Destination);
            Assert.That(col.r, Is.GreaterThan(220), "red destination arrow");
            Assert.That(col.g, Is.LessThan(100));
            Assert.That(col.b, Is.LessThan(100));
            Assert.That(MapMarkers.Shape(MarkerKind.Destination), Is.EqualTo(MapMarkers.Shape(MarkerKind.Player)), "directional dart SDF");
            Assert.That(MapMarkers.Reach(MarkerKind.Destination), Is.EqualTo(MapMarkers.Reach(MarkerKind.Player)));
            var m = MapMarker.Of(MarkerKind.Destination, Vector3.zero);
            Assert.That(m.Pinned, Is.True, "story destination stays pinned on the minimap rim");
            Assert.That(m.Layer, Is.EqualTo(3), "drawn above exits, people, save spheres and chests, under the player");
        }

        [Test]
        public void DestinationDirectionPointsTowardTargetAndSmoothsNearDoorwayLine()
        {
            // Point target: points straight from player toward destination.
            var east = MapMarkers.DestinationDirection(Vector2.zero, new Vector2(100, 0), default, default, false, 100);
            Assert.That(east.x, Is.EqualTo(1f).Within(1e-4f));
            Assert.That(east.y, Is.EqualTo(0f).Within(1e-4f));

            var southWest = MapMarkers.DestinationDirection(new Vector2(20, 20), new Vector2(10, 10), default, default, false, 100);
            Assert.That(southWest.x, Is.EqualTo(-Mathf.Sqrt(0.5f)).Within(1e-4f));
            Assert.That(southWest.y, Is.EqualTo(-Mathf.Sqrt(0.5f)).Within(1e-4f));

            // Coincident point falls back cleanly to up.
            var same = MapMarkers.DestinationDirection(new Vector2(5, 5), new Vector2(5, 5), default, default, false, 100);
            Assert.That(same, Is.EqualTo(Vector2.up));

            // Two-point doorway line along y = 10 from x = -40..40 (midpoint (0, 10)):
            // player standing at (30, 0) is distance 10 from the segment (< 0.15 * 100 = 15),
            // so the arrow points straight perpendicular (+y) into the doorway rather than diagonally left to (0, 10).
            var lineA = new Vector2(-40, 10);
            var lineB = new Vector2(40, 10);
            var mid = (lineA + lineB) * 0.5f;
            var near = MapMarkers.DestinationDirection(new Vector2(30, 0), mid, lineA, lineB, true, 100);
            Assert.That(near.x, Is.EqualTo(0f).Within(1e-4f));
            Assert.That(near.y, Is.EqualTo(1f).Within(1e-4f));

            // Farther than 0.20 * 100 = 20 from the segment (player at (30, -30), dist 40):
            // points directly from player toward midpoint (0, 10).
            var far = MapMarkers.DestinationDirection(new Vector2(30, -30), mid, lineA, lineB, true, 100);
            var expectedFar = (mid - new Vector2(30, -30)).normalized;
            Assert.That(far.x, Is.EqualTo(expectedFar.x).Within(1e-4f));
            Assert.That(far.y, Is.EqualTo(expectedFar.y).Within(1e-4f));
        }

        [Test]
        public void LegendCoversEveryDrawnMarkerKind()
        {
            Assert.That(MapView.LegendKinds.Length, Is.EqualTo(MapView.LegendNames.Length));
            Assert.That(MapView.LegendKinds.Length, Is.EqualTo(MapView.LegendAlways.Length));
            var seen = new System.Collections.Generic.HashSet<MarkerKind>();
            for (int i = 0; i < MapView.LegendKinds.Length; i++)
            {
                Assert.That(seen.Add(MapView.LegendKinds[i]), Is.True, $"duplicate legend kind {MapView.LegendKinds[i]}");
                Assert.That(string.IsNullOrWhiteSpace(MapView.LegendNames[i]), Is.False, $"empty legend name for {MapView.LegendKinds[i]}");
            }
            foreach (MarkerKind kind in System.Enum.GetValues(typeof(MarkerKind)))
            {
                if (kind == MarkerKind.None) continue;
                Assert.That(seen.Contains(kind), Is.True, $"MarkerKind.{kind} is missing from MapView.LegendKinds");
            }
            // Creature (red dots), OpenedChest, and Destination must always be visible in the legend.
            foreach (var always in new[] { MarkerKind.Player, MarkerKind.Party, MarkerKind.Person, MarkerKind.Creature, MarkerKind.Destination, MarkerKind.SaveSphere, MarkerKind.Chest, MarkerKind.OpenedChest, MarkerKind.Exit })
            {
                int idx = System.Array.IndexOf(MapView.LegendKinds, always);
                Assert.That(idx, Is.GreaterThanOrEqualTo(0), $"missing {always}");
                Assert.That(MapView.LegendAlways[idx], Is.True, $"MarkerKind.{always} should always appear in the legend");
            }
        }
    }
}
