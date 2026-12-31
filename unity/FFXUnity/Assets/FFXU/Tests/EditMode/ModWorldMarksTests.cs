// FFXU (lane B602, mp-world-marks): mod API 62's map markers — the heading arrow in map space, the player, ping and
// waypoint icons, over_fog, the larger caps (and the old ones for older mods).
using System;
using System.Collections.Generic;
using FFXU.Modding;
using FFXU.Runtime;
using FFXU.Runtime.RoomMap;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests
{
    public sealed class ModWorldMarksTests
    {
        // ---- the heading arrow -------------------------------------------------------------------------------------

        // looking straight down with yaw 0 the map's up is Unity's +z and its right +x
        private static MapProjector Down(float yaw) =>
            new MapProjector(new MapPose(MapData.World(10, -5, 20), yaw, 90, 200, 30), new Vector2(400, 400), 500);

        [TestCase(0f, 1f, 0f)]
        [TestCase(Mathf.PI / 2, 0f, 1f)]
        [TestCase(Mathf.PI, -1f, 0f)]
        [TestCase(-Mathf.PI / 2, 0f, -1f)]
        [TestCase(Mathf.PI / 4, .70711f, .70711f)]
        [TestCase(Mathf.PI * 2 + Mathf.PI / 2, 0f, 1f)]
        public void TheArrowPointsAlongItsHeadingOnTheMap(float heading, float x, float y)
        {
            Assert.That(MapMarkers.TryHeading(Down(0), MapData.World(10, -5, 20), heading, out var up), Is.True);
            Assert.That(up.x, Is.EqualTo(x).Within(.01f));
            Assert.That(up.y, Is.EqualTo(y).Within(.01f));
        }

        [Test]
        public void TheArrowTurnsWithTheMinimap()
        {
            // the map turned a quarter (its heading is Unity's +x): what pointed right now points up
            Assert.That(MapMarkers.TryHeading(Down(90), MapData.World(10, -5, 20), 0, out var up), Is.True);
            Assert.That(up.x, Is.EqualTo(0).Within(.01f));
            Assert.That(up.y, Is.EqualTo(1).Within(.01f));
        }

        [Test]
        public void TheArrowPointsWhereThatHeadingWalksInFieldSpace()
        {
            // a heading h walks along (cos h, sin h) in the field's own x and z: the arrow points at the next step
            var projector = new MapProjector(new MapPose(MapData.World(10, -5, 20), 37, 56, 300, 30), new Vector2(900, 700), 900);
            for (int i = 0; i < 12; i++)
            {
                float h = i * Mathf.PI / 6;
                Assert.That(MapMarkers.TryHeading(projector, MapData.World(10, -5, 20), h, out var up), Is.True);
                projector.Project(MapData.World(10, -5, 20), out var from);
                projector.Project(MapData.World(10 + Mathf.Cos(h) * 2, -5, 20 + Mathf.Sin(h) * 2), out var to);
                Assert.That(Vector2.Angle(up, to - from), Is.LessThan(2f), $"heading {h}");
            }
        }

        [Test]
        public void NoHeadingIsNoArrow()
        {
            Assert.That(MapMarkers.TryHeading(Down(0), MapData.World(10, -5, 20), float.NaN, out var up), Is.False);
            Assert.That(up, Is.EqualTo(Vector2.up), "drawn upright");
        }

        // ---- the icons ---------------------------------------------------------------------------------------------

        private static MapMarker Mark(MarkerKind look, float facing = float.NaN) =>
            new MapMarker { Icon = MarkerKind.Mod, Look = look, Facing = facing, Size = 1, Colour = MapMarkers.Colour(look) };

        [Test]
        public void ThePlayerIconIsAnArrowWithAHeadingAndARingWithout()
        {
            Assert.That(MapMarkers.ShapeOf(Mark(MarkerKind.OtherPlayer, 1)), Is.EqualTo(MapMarkers.Shape(MarkerKind.Player)), "the dart");
            Assert.That(MapMarkers.ShapeOf(Mark(MarkerKind.OtherPlayer)), Is.EqualTo(MapMarkers.RingShape), "a ring points nowhere");
            foreach (MarkerKind kind in Enum.GetValues(typeof(MarkerKind)))
                Assert.That(MapMarkers.Shape(kind), Is.Not.EqualTo(MapMarkers.RingShape), $"no other marker's, a party dot least of all: {kind}");
            Assert.That(MapMarkers.RadiusOf(Mark(MarkerKind.OtherPlayer)), Is.EqualTo(MapMarkers.Radius(MarkerKind.Mod)), "as large as a star");
            Assert.That(MapMarkers.RadiusOf(Mark(MarkerKind.OtherPlayer, 1)), Is.EqualTo(MapMarkers.Radius(MarkerKind.OtherPlayer)));
            Assert.That(MapMarkers.Colour(MarkerKind.OtherPlayer), Is.Not.EqualTo(MapMarkers.Colour(MarkerKind.Player)), "never the player's own gold");
            Assert.That(MapMarkers.Radius(MarkerKind.OtherPlayer), Is.LessThan(MapMarkers.Radius(MarkerKind.Player)));
        }

        [Test]
        public void OnlyThePlayerIconTurnsTheOthersGetAPointer()
        {
            Assert.That(MapMarkers.Turns(Mark(MarkerKind.OtherPlayer, 1)), Is.True);
            foreach (var look in new[] { MarkerKind.Mod, MarkerKind.Chest, MarkerKind.Ping, MarkerKind.Waypoint, MarkerKind.Exit })
                Assert.That(MapMarkers.Turns(Mark(look, 1)), Is.False, look.ToString());
            Assert.That(MapMarkers.Turns(MapMarker.Of(MarkerKind.OneWay, Vector3.zero)), Is.True, "the game's own arrows turn as before");
        }

        [Test]
        public void TheWaypointHasItsOwnShapeAndBothAreInTheLegend()
        {
            int pin = MapMarkers.Shape(MarkerKind.Waypoint);
            foreach (MarkerKind kind in Enum.GetValues(typeof(MarkerKind)))
                if (kind != MarkerKind.Waypoint) Assert.That(MapMarkers.Shape(kind), Is.Not.EqualTo(pin), kind.ToString());
            Assert.That(MapView.LegendKinds, Does.Contain(MarkerKind.Waypoint));
            Assert.That(MapView.LegendKinds, Does.Contain(MarkerKind.OtherPlayer));
            Assert.That(MapMarkers.LegendOf(Mark(MarkerKind.Waypoint)), Is.EqualTo(MarkerKind.Waypoint));
            Assert.That(MapMarkers.LegendOf(Mark(MarkerKind.Ping)), Is.EqualTo(MarkerKind.Ping));
            Assert.That(MapMarkers.LegendOf(Mark(MarkerKind.Chest)), Is.EqualTo(MarkerKind.Mod), "as in API 37: a mod's chest is a mod's marker");
        }

        [Test]
        public void MarksOfASpotStayOnItAndThingsStillMoveApart()
        {
            foreach (var look in new[] { MarkerKind.OtherPlayer, MarkerKind.Ping, MarkerKind.Waypoint })
                Assert.That(MapMarkers.StandsStill(Mark(look)), Is.True, look.ToString());
            Assert.That(MapMarkers.StandsStill(Mark(MarkerKind.Mod)), Is.False);
            Assert.That(MapMarkers.StandsStill(MapMarker.Of(MarkerKind.Ping, Vector3.zero)), Is.False, "the game's own ping as before");
        }

        [Test]
        public void AModsPingHasAHueOfItsOwn()
        {
            Color.RGBToHSV(MapMarkers.ModColour(MarkerKind.Ping), out float ping, out _, out _);
            foreach (var kind in new[] { MarkerKind.Player, MarkerKind.Exit, MarkerKind.Chest, MarkerKind.Ping })
            {
                Color.RGBToHSV(MapMarkers.Colour(kind), out float hue, out _, out _);
                Assert.That(Mathf.Abs(Mathf.DeltaAngle(ping * 360, hue * 360)), Is.GreaterThan(20), kind.ToString());
            }
            Assert.That(MapMarkers.Colour(MarkerKind.Ping), Is.EqualTo(new Color32(255, 240, 150, 255)), "a ping that is no mod's keeps its look");
        }

        [Test]
        public void APingsRingStaysSmallOnTheMinimap()
        {
            float dot = MapMarkers.Radius(MarkerKind.Ping), widest = MapMarkers.PingRing(dot) * 2.25f;
            Assert.That(widest, Is.EqualTo((dot * 1.26f + 1) * 1.5f).Within(.001f), "1.5 times the dot as drawn, its outline with it");
            Assert.That(widest, Is.LessThan(MapMarkers.Radius(MarkerKind.Player) * 1.7f * 2.12f / 3), "under a third of the old ring");
        }

        /// <summary>The room map draws the same ring as the minimap: beside the dot it belongs to, not across its neighbours.</summary>
        [TestCase(1f)]
        [TestCase(1.5f)]
        [TestCase(3f)]
        public void APingsRingIsAsSmallOnTheRoomMap(float size)
        {
            float dot = MapMarkers.Radius(MarkerKind.Ping) * size;
            using var mesh = new MarkerMesh();
            mesh.Clear();
            MapMarkers.AddPingRing(mesh, Vector2.zero, MapMarkers.PingRing(dot), MapMarkers.ModColour(MarkerKind.Ping), 1, .5f);
            mesh.Upload();
            var data = new List<Vector4>();
            mesh.Mesh.GetUVs(1, data);
            Assert.That(mesh.Count, Is.EqualTo(1));
            Assert.That(data[0].x, Is.EqualTo(MapMarkers.PulseShape));
            Assert.That(data[0].y * 2.25f, Is.EqualTo((dot * 1.26f + 1) * 1.5f).Within(.001f), "1.5 times the dot as drawn");
            Assert.That(data[0].z, Is.EqualTo(1), "the small ring's own line, from the dot's edge on");
        }

        /// <summary>Lane B617: the player's arrow is drawn over a ping it stands on, so that ping's ring comes out from under it.</summary>
        [TestCase(1f)]
        [TestCase(1.28f)]
        public void APingUnderTheOwnArrowIsSeenByItsRing(float size)
        {
            float arrow = MapMarkers.Radius(MarkerKind.Player) * size * MapMarkers.Reach(MarkerKind.Player);
            float dot = MapMarkers.Radius(MarkerKind.Ping) * size;
            Assert.That(MapMarkers.PingRing(dot) * WidestRing, Is.LessThan(arrow), "its usual ring would be hidden");
            Assert.That(MapMarkers.PingRing(dot, 0, arrow) * WidestRing, Is.GreaterThan(arrow * 1.1f));
            Assert.That(MapMarkers.PingRing(dot, arrow + 1, arrow), Is.EqualTo(MapMarkers.PingRing(dot)), "beside the arrow it is as small as ever");
        }

        [Test]
        public void OnlyAWaypointsPinStandsOverItsSpot()
        {
            var at = new Vector2(30, -12);
            foreach (var look in new[] { MarkerKind.OtherPlayer, MarkerKind.Ping, MarkerKind.Mod })
                Assert.That(MapMarkers.Standing(Mark(look), at, 9, false), Is.EqualTo(at), look.ToString());
            Assert.That(Vector2.Distance(MapMarkers.Standing(Mark(MarkerKind.Waypoint), at, 9, false), at + new Vector2(0, 9 * MapMarkers.PinTip)), Is.LessThan(1e-4f), "its tip on the spot");
            Assert.That(MapMarkers.Standing(Mark(MarkerKind.Waypoint), at, 9, true), Is.EqualTo(at), "on the rim the pointer says where");
        }

        // ---- a ping under a player's arrow (lane B617) -------------------------------------------------------------

        /// <summary>The minimap's own marker pass (<c>MapView.Mark</c>) over the markers given here, one pixel a unit
        /// from its middle, and the quads it drew, the lowest first.</summary>
        private sealed class Minimap : IMapMarkerSource, IDisposable
        {
            public const float Unit = 1.28f; // pixels a UI unit, as in the report
            private const System.Reflection.BindingFlags Any = System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic
                | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static;
            private readonly MapView _previous = MapView.Instance;
            private readonly GameObject _go = new GameObject("Marks on the minimap test");
            private readonly MapRenderer _renderer = new MapRenderer();
            private readonly MapView _view;
            private MapMarker[] _markers = Array.Empty<MapMarker>();

            public Minimap()
            {
                _view = _go.AddComponent<MapView>();
                typeof(MapView).GetField("_renderer", Any).SetValue(_view, _renderer);
                MapMarkers.Register(this);
            }

            public void Collect(MapMarkerList markers) { foreach (var m in _markers) markers.Add(m); }

            public List<(int Shape, float Radius, Vector2 At, Color32 Colour)> Draw(params MapMarker[] markers)
            {
                _markers = markers;
                var frame = new MapFrame
                { Pose = new MapPose(Vector3.zero, 0, 90, MapPose.DistanceForRadius(112, 30), 30), Width = 224, Height = 224, Extent = 900 };
                _view.Mark(GameStateView.ActorFrameList.Empty, frame, new MapSettings(), Unit, 0);
                var mesh = _renderer.Markers;
                mesh.Upload();
                var data = new List<Vector4>();
                mesh.Mesh.GetUVs(1, data);
                var corners = mesh.Mesh.vertices;
                var colours = mesh.Mesh.colors32;
                var quads = new List<(int, float, Vector2, Color32)>();
                for (int v = 0; v < mesh.Count * 4; v += 4)
                    quads.Add(((int)data[v].x, data[v].y, (corners[v] + corners[v + 2]) * .5f, colours[v]));
                return quads;
            }

            public void Dispose()
            {
                MapMarkers.Unregister(this);
                _renderer.Dispose();
                // Awake may have made this the instance, and OnDestroy does not run on every edit-mode teardown
                typeof(MapView).GetProperty("Instance", Any).SetValue(null, _previous);
                UnityEngine.Object.DestroyImmediate(_go);
            }
        }

        private static MapMarker Mark(MarkerKind look, float facing, float x) => new MapMarker
        {
            Icon = MarkerKind.Mod, Look = look, Facing = facing, Size = 1, Colour = MapMarkers.ModColour(look), Layer = 3, Pinned = true,
            OverFog = true, Pulses = look == MarkerKind.Ping, Position = new Vector3(x, 0, 0)
        };

        /// <summary>Where the one quad of that shape and icon is in what was drawn.</summary>
        private static int Find(List<(int Shape, float Radius, Vector2 At, Color32 Colour)> drawn, int shape, MarkerKind look)
        {
            var c = MapMarkers.ModColour(look);
            bool Same((int Shape, float Radius, Vector2 At, Color32 Colour) q) =>
                q.Shape == shape && (q.Colour.r, q.Colour.g, q.Colour.b) == (c.r, c.g, c.b);
            Assert.That(drawn.FindAll(Same).Count, Is.EqualTo(1), $"one {look} of shape {shape}");
            return drawn.FindIndex(Same);
        }

        private const float WidestRing = 2.05f; // MapMarkers.shader, shape 6: the ring's last radius, in its own radii

        /// <summary>A teammate pings where they stand, so everybody else sees it under the teammate's own
        /// arrow.</summary>
        [TestCase(1.5f, 60f, TestName = "ATeammatesPingIsSeenByItsRing_UnderTheirArrow")]
        [TestCase(float.NaN, 60f, TestName = "ATeammatesPingIsSeenByItsRing_UnderTheirRingWithoutAHeading")]
        [TestCase(1.5f, 500f, TestName = "ATeammatesPingIsSeenByItsRing_UnderTheirArrowOnTheRim")]
        public void ATeammatesPingIsSeenByItsRing(float heading, float x)
        {
            using var map = new Minimap();
            var them = Mark(MarkerKind.OtherPlayer, heading, x);
            foreach (bool pingFirst in new[] { false, true })
            {
                var ping = Mark(MarkerKind.Ping, float.NaN, x);
                var me = MapMarker.Of(MarkerKind.Player, Vector3.zero);
                var drawn = pingFirst ? map.Draw(me, ping, them) : map.Draw(me, them, ping);
                var arrow = drawn[Find(drawn, MapMarkers.ShapeOf(them), MarkerKind.OtherPlayer)];
                var ring = drawn[Find(drawn, MapMarkers.PulseShape, MarkerKind.Ping)];
                var dot = drawn[Find(drawn, MapMarkers.Shape(MarkerKind.Ping), MarkerKind.Ping)];
                float reach = arrow.Radius * MapMarkers.ReachOf(them), off = Vector2.Distance(arrow.At, ring.At);
                Assert.That(off, Is.LessThan(reach / 2), "the arrow is over the ping");
                Assert.That(off + ring.Radius * WidestRing, Is.GreaterThan(reach * 1.1f), $"out from under it, the ping first: {pingFirst}");
                Assert.That(ring.Radius, Is.EqualTo(MapMarkers.PingRing(dot.Radius, off, reach)).Within(.01f), "by the rule of our own arrow");
            }
        }

        [Test]
        public void APingBesideATeammateKeepsItsSmallRing()
        {
            using var map = new Minimap();
            var drawn = map.Draw(MapMarker.Of(MarkerKind.Player, Vector3.zero), Mark(MarkerKind.OtherPlayer, 1, 60), Mark(MarkerKind.Ping, float.NaN, 72));
            float dot = drawn[Find(drawn, MapMarkers.Shape(MarkerKind.Ping), MarkerKind.Ping)].Radius;
            Assert.That(drawn[Find(drawn, MapMarkers.PulseShape, MarkerKind.Ping)].Radius, Is.EqualTo(MapMarkers.PingRing(dot)).Within(.001f));
        }

        /// <summary>The marks come in another order when they are drawn again after a battle, or when the teammate
        /// appears late.</summary>
        [Test]
        public void ATeammatesArrowIsOverTheirPingWhicheverWasAddedFirst()
        {
            using var map = new Minimap();
            var me = MapMarker.Of(MarkerKind.Player, Vector3.zero);
            var them = Mark(MarkerKind.OtherPlayer, 1.5f, 60);
            var ping = Mark(MarkerKind.Ping, float.NaN, 60);
            var arrowFirst = map.Draw(me, them, ping);
            var pingFirst = map.Draw(me, ping, them);
            foreach (var drawn in new[] { arrowFirst, pingFirst })
            {
                int ring = Find(drawn, MapMarkers.PulseShape, MarkerKind.Ping), dot = Find(drawn, MapMarkers.Shape(MarkerKind.Ping), MarkerKind.Ping);
                int arrow = Find(drawn, MapMarkers.Shape(MarkerKind.OtherPlayer), MarkerKind.OtherPlayer);
                Assert.That(new[] { ring, dot, arrow }, Is.Ordered.Ascending, $"ring, dot, arrow; the ping first: {drawn == pingFirst}");
                Assert.That(arrow, Is.LessThan(drawn.Count - 1), "and our own arrow over them all");
                Assert.That(drawn[drawn.Count - 1].Colour, Is.EqualTo(me.Colour));
            }
            Assert.That(pingFirst, Is.EqualTo(arrowFirst), "the same picture");
        }

        /// <summary>Close to our own arrow a teammate's is drawn at 70%: the ring fits the arrow as it is drawn, and
        /// the larger of the two when both lie on the ping.</summary>
        [TestCase(25f, false)]
        [TestCase(0f, true)]
        public void ATeammatesPingCloseToUsHasTheRingOfTheArrowOverIt(float x, bool underOurs)
        {
            using var map = new Minimap();
            var me = MapMarker.Of(MarkerKind.Player, Vector3.zero);
            var them = Mark(MarkerKind.OtherPlayer, 1.5f, x);
            var ping = Mark(MarkerKind.Ping, float.NaN, x);
            foreach (bool pingFirst in new[] { false, true })
            {
                var drawn = pingFirst ? map.Draw(me, ping, them) : map.Draw(me, them, ping);
                float arrow = drawn[Find(drawn, MapMarkers.Shape(MarkerKind.OtherPlayer), MarkerKind.OtherPlayer)].Radius;
                Assert.That(arrow, Is.EqualTo(MapMarkers.Radius(MarkerKind.OtherPlayer) * Minimap.Unit * .7f).Within(.001f), "smaller beside us");
                float reach = underOurs ? MapMarkers.Radius(MarkerKind.Player) * Minimap.Unit * MapMarkers.Reach(MarkerKind.Player)
                    : arrow * MapMarkers.Reach(MarkerKind.OtherPlayer);
                float dot = drawn[Find(drawn, MapMarkers.Shape(MarkerKind.Ping), MarkerKind.Ping)].Radius;
                float ring = drawn[Find(drawn, MapMarkers.PulseShape, MarkerKind.Ping)].Radius;
                Assert.That(ring, Is.EqualTo(MapMarkers.PingRing(dot, 0, reach)).Within(.01f), $"the ping first: {pingFirst}");
                Assert.That(ring * WidestRing, Is.GreaterThan(reach * 1.1f));
            }
        }

        /// <summary>A coral dot is a creature's in the legend; on the dark bar only a rim around it shows the ping's dark outline.</summary>
        [Test]
        public void ThePingsLegendIconIsNotACreaturesDot()
        {
            int ping = MapMarkers.LegendShape(MarkerKind.Ping);
            foreach (var kind in MapView.LegendKinds)
                if (kind != MarkerKind.Ping) Assert.That(MapMarkers.LegendShape(kind), Is.EqualTo(MapMarkers.Shape(kind)).And.Not.EqualTo(ping), kind.ToString());
            Assert.That(ping, Is.Not.EqualTo(MapMarkers.RingShape));
            string shader = System.IO.File.ReadAllText(System.IO.Path.Combine(Application.dataPath, "FFXU/Runtime/Map/Resources/MapMarkers.shader"));
            Assert.That(shader, Does.Contain($"shape == {ping})"), "the shader draws it");
        }

        [Test]
        public void APingsRingMovesThirtyTimesASecond()
        {
            var seen = new HashSet<float>();
            for (int frame = 0; frame < 240; frame++) seen.Add(MapMarkers.PingPhase(1000 + frame / 240.0)); // one second at 240 fps
            Assert.That(seen.Count, Is.InRange(29, 31));
            foreach (float phase in seen) Assert.That(phase, Is.InRange(0f, 1f));
        }

        [Test]
        public void AnotherPlayerBesideTheOwnArrowIsSmallerAndNotMoved()
        {
            Assert.That(MapMarkers.PeerScale(0, 8, 10, 1), Is.EqualTo(.7f), "on the same spot");
            Assert.That(MapMarkers.PeerScale(8 + 10 + 6, 8, 10, 1), Is.EqualTo(.7f).Within(.001f), "6 units between the outlines");
            Assert.That(MapMarkers.PeerScale(8 + 10 + 7, 8, 10, 1), Is.InRange(.8f, .9f), "no jump");
            Assert.That(MapMarkers.PeerScale(8 + 10 + 8, 8, 10, 1), Is.EqualTo(1));
            Assert.That(MapMarkers.PeerScale(2 * (8 + 10 + 6), 16, 20, 2), Is.EqualTo(.7f).Within(.001f), "the same at twice the size");
        }

        [Test]
        public void AKnownPlaceGivesTheSameHeading()
        {
            var projector = new MapProjector(new MapPose(MapData.World(10, -5, 20), 37, 56, 300, 30), new Vector2(900, 700), 900);
            var spot = MapData.World(40, -5, 60);
            Assert.That(projector.Project(spot, out var from), Is.True);
            for (float h = -3; h < 3; h += .5f)
            {
                Assert.That(MapMarkers.TryHeading(projector, spot, h, out var whole), Is.True);
                Assert.That(MapMarkers.TryHeading(projector, spot, from, h, out var known), Is.True);
                Assert.That(known, Is.EqualTo(whole));
            }
        }

        // ---- the legend and the key hints ---------------------------------------------------------------------------

        // the room map's panel at 1280x720 is 1087 wide, at 1920x1080 1200 or more; the foot as MapView builds it
        [TestCase(1087f, true)]
        [TestCase(1087f, false)]
        [TestCase(1706f, true)]
        [TestCase(674f, true)]
        public void TheFullLegendNeverReachesTheKeyHints(float panel, bool every)
        {
            using var host = new BattleMenuListFitTests.LayoutHost();
            var sheet = Resources.Load<UnityEngine.UIElements.StyleSheet>("ffxu-map");
            Assert.That(sheet, Is.Not.Null);
            host.Root.styleSheets.Add(sheet);
            UnityEngine.UIElements.VisualElement Row(UnityEngine.UIElements.VisualElement parent, string style)
            {
                var e = new UnityEngine.UIElements.VisualElement(); e.AddToClassList(style); parent.Add(e); return e;
            }
            void Word(UnityEngine.UIElements.VisualElement parent, string style, string text)
            {
                var l = new UnityEngine.UIElements.Label(text); l.AddToClassList(style); parent.Add(l);
            }
            var chrome = Row(host.Root, "map-chrome");
            chrome.style.width = panel; chrome.style.height = 600;
            var foot = Row(chrome, "map-foot");
            var legend = Row(foot, "map-row");
            for (int i = 0; i < MapView.LegendKinds.Length; i++)
            {
                var item = MapFoot.Item(legend, MapView.LegendNames[i], every || MapView.LegendAlways[i]);
                for (int n = MapView.LegendKinds[i] == MarkerKind.OtherPlayer ? 2 : 1; n > 0; n--)
                {
                    var icon = new UnityEngine.UIElements.Image(); icon.AddToClassList("map-icon"); item.Insert(0, icon);
                }
            }
            var hints = Row(foot, "map-row");
            foreach (var (key, what) in new[] { ("Drag", "Orbit"), ("Wheel", "Zoom"), ("Right-drag", "Pan") }) { Word(hints, "map-key", key); Word(hints, "map-hint", what); }
            var close = new UnityEngine.UIElements.Button(); close.AddToClassList("map-close"); hints.Add(close);
            Word(close, "map-key", "M"); Word(close, "map-hint", "Close");

            var fit = new MapFoot(foot, legend, hints);
            for (int frame = 0; frame < 6; frame++) { host.LayoutAt(1920, 1080, 1); fit.Fit(); }
            int level = fit.Level;
            host.LayoutAt(1920, 1080, 1);
            float free = hints.layout.xMin - legend.layout.xMax;
            Debug.Log($"foot {panel}: every row {every}, legend {legend.layout.width:F0}, hints {hints.layout.width:F0}, free {free:F0}, level {level}");
            Assert.That(free, Is.GreaterThanOrEqualTo(MapFoot.Gap - .5f), "clear of the hints");
            Assert.That(hints.layout.xMax, Is.LessThanOrEqualTo(foot.contentRect.xMax + .5f), "and the hints inside the foot");
            if (panel > 1000) Assert.That(legend.layout.height, Is.LessThanOrEqualTo(foot.contentRect.height + .5f), "its rows fit the bar");
            for (int frame = 0; frame < 4; frame++) { fit.Fit(); Assert.That(fit.Level, Is.EqualTo(level), "it settles"); host.LayoutAt(1920, 1080, 1); }
            if (!every && panel > 1000) Assert.That(level, Is.EqualTo(0), "the words stay while there is room");
        }

        // ---- over_fog ----------------------------------------------------------------------------------------------

        [Test]
        public void OverFogShowsAMarkWhereTheFogHidesAChest()
        {
            var hidden = new byte[MapFog.BitmapBytes];
            var mark = Mark(MarkerKind.OtherPlayer);
            Assert.That(MapFog.ShowsMarker(true, hidden, 0, 0, 40f, mark), Is.False, "fogged unless asked");
            mark.OverFog = true;
            Assert.That(MapFog.ShowsMarker(true, hidden, 0, 0, 40f, mark), Is.True);
            Assert.That(MapFog.AlwaysVisible(mark), Is.True, "and it does not fade with the fog's edge");
            Assert.That(MapFog.ShowsMarker(true, hidden, 0, 0, 40f, MapMarker.Of(MarkerKind.Chest, Vector3.zero)), Is.False);
        }

        [Test]
        public void TheMapHoldsEveryModsMarkersBesideTheRoomsOwn()
        {
            Assert.That(MarkerMesh.Capacity, Is.GreaterThanOrEqualTo(ModMarkerRegistry.MaxMarkers62 + 128));
            Assert.That(MarkerMesh.Quads, Is.GreaterThanOrEqualTo(MarkerMesh.Capacity * 3), "a mark, its rim pointer or heading, its ring");
        }
    }

    public sealed partial class ModdingTests
    {
        [Test]
        public void Api62MarkersTakeTheNewIconsHeadingAndOverFog()
        {
            Write("m62", @"
                ffxu.map_markers.set('p', { room = 7, x = 1, y = 2, z = 3, icon = 'player', heading = 1.5, over_fog = true, label = 'Ann' })
                ffxu.map_markers.set('g', { room = 7, x = 1, y = 2, z = 3, icon = 'ping' })
                ffxu.map_markers.set('w', { room = 7, x = 1, y = 2, z = 3, icon = 'waypoint', pinned = false })
                ffxu.map_markers.set('s', { room = 7, x = 1, y = 2, z = 3 })
                local out = {}
                for _, r in ipairs(ffxu.map_markers.list()) do
                    out[#out + 1] = r.icon .. ',' .. tostring(r.heading) .. ',' .. tostring(r.over_fog) .. ',' .. tostring(r.pinned)
                end
                ffxu.log(table.concat(out, ' '))
            ", Toml("m62", 62));
            var host = Load();
            Assert.That(host.Find("m62").Running, Is.True, host.Find("m62").Error);
            Assert.That(LastLine(_services, "m62"), Is.EqualTo("player,1.5,true,true ping,nil,false,true waypoint,nil,false,false star,nil,false,false"));
            var p = host.Markers.Find("m62", "p").Marker;
            Assert.That(p.Icon, Is.EqualTo(MarkerKind.Mod), "never taken for the player's own arrow");
            Assert.That(p.Look, Is.EqualTo(MarkerKind.OtherPlayer));
            Assert.That(p.Facing, Is.EqualTo(1.5f));
            Assert.That(p.OverFog, Is.True);
            Assert.That(p.Layer, Is.EqualTo(3), "over the room's things, under the player's arrow");
            var g = host.Markers.Find("m62", "g").Marker;
            Assert.That(g.Colour, Is.EqualTo(MapMarkers.ModColour(MarkerKind.Ping)));
            Assert.That(g.Pulses, Is.False, "a ping that stays is a still dot");
            Assert.That(host.Markers.Find("m62", "s").Marker.Layer, Is.EqualTo(2), "the star as in API 37");
            host.UnloadAll();
        }

        /// <summary>A coordinate can come from a peer: a number that is finite in Lua and none in a float is refused.</summary>
        [Test]
        public void ModWorldMarksRefuseACoordinateNoFloatCanHold()
        {
            Write("far", @"
                local function try(k, v) local s = { room = 7, x = 1, y = 2, z = 3 }; s[k] = v
                    local ok, why = pcall(ffxu.map_markers.set, 'a', s) return ok and 'taken' or (string.find(why, ""'"" .. k .. ""' must be a finite number"", 1, true) and 'refused' or why) end
                ffxu.log(try('x', 1e39) .. ' ' .. try('y', -1e39) .. ' ' .. try('z', 1e308) .. ' ' .. #ffxu.map_markers.list() .. ' ' .. try('x', 3e38))
            ", Toml("far", 37));
            var host = Load();
            Assert.That(host.Find("far").Running, Is.True, host.Find("far").Error);
            Assert.That(LastLine(_services, "far"), Is.EqualTo("refused refused refused 0 taken"));
            host.UnloadAll();
        }

        [Test]
        public void Api62MarkersRefuseABadHeadingAndOlderModsSeeNoneOfIt()
        {
            Write("m62", @"
                local base = { room = 7, x = 1, y = 2, z = 3 }
                local function try(k, v) local s = { room = 7, x = 1, y = 2, z = 3 }; s[k] = v; return tostring((pcall(ffxu.map_markers.set, 'a', s))) end
                ffxu.log(try('heading', 'north') .. ' ' .. try('heading', 0 / 0) .. ' ' .. try('heading', 1 / 0) .. ' ' .. try('icon', 'ball')
                    .. ' ' .. try('over_fog', 1) .. ' ' .. #ffxu.map_markers.list())
            ", Toml("m62", 62));
            Write("m61", @"
                local fine, why = pcall(ffxu.map_markers.set, 'a', { room = 7, x = 1, y = 2, z = 3, icon = 'player' })
                ffxu.map_markers.set('b', { room = 7, x = 1, y = 2, z = 3, heading = 'north', over_fog = true })
                local r = ffxu.map_markers.list()[1]
                ffxu.log(tostring(fine) .. ' ' .. tostring(string.find(why, 'player', 1, true)) .. ' ' .. tostring(r.heading) .. ' ' .. tostring(r.over_fog))
            ", Toml("m61", 61));
            var host = Load();
            Assert.That(host.Find("m62").Running, Is.True, host.Find("m62").Error);
            Assert.That(host.Find("m61").Running, Is.True, host.Find("m61").Error);
            Assert.That(LastLine(_services, "m62"), Is.EqualTo("false false false false false 0"));
            Assert.That(LastLine(_services, "m61"), Is.EqualTo("false nil nil nil"), "API 37's icons and fields only");
            Assert.That(host.Markers.Find("m61", "b").Marker.OverFog, Is.False);
            Assert.That(float.IsNaN(host.Markers.Find("m61", "b").Marker.Facing), Is.True);
            host.UnloadAll();
        }

        [Test]
        public void Api62ModsHoldSixtyFourMarkersAndAllModsAHundredAndTwentyEight()
        {
            const string fill = @"
                local ok = 0
                for i = 1, 70 do if pcall(ffxu.map_markers.set, 'm' .. i, { room = 1, x = i, y = 0, z = 0 }) then ok = ok + 1 end end
                ffxu.log(ok)
            ";
            Write("a-new", fill, Toml("a-new", 62));
            Write("b-old", fill, Toml("b-old", 37));
            Write("c-new", fill, Toml("c-new", 62));
            Write("d-new", fill, Toml("d-new", 62));
            var host = Load();
            var held = new List<string>();
            foreach (string id in new[] { "a-new", "b-old", "c-new", "d-new" })
            {
                Assert.That(host.Find(id).Running, Is.True, host.Find(id).Error);
                held.Add(LastLine(_services, id));
            }
            Assert.That(held, Is.EqualTo(new[] { "64", "16", "48", "0" }), "64 a mod, an older one 16 beside them, 128 in all");
            Assert.That(host.Markers.Markers.Count, Is.EqualTo(128));
            host.UnloadAll();
        }

        [Test]
        public void Api62OlderModsKeepSixtyFourBetweenThem()
        {
            const string fill = @"
                local ok = 0
                for i = 1, 17 do if pcall(ffxu.map_markers.set, 'm' .. i, { room = 1, x = i, y = 0, z = 0 }) then ok = ok + 1 end end
                ffxu.log(ok)
            ";
            Write("a-new", fill, Toml("a-new", 62));
            for (int i = 0; i < 5; i++) Write("old" + i, fill, Toml("old" + i, 37));
            var host = Load();
            Assert.That(LastLine(_services, "a-new"), Is.EqualTo("17"));
            var old = new List<string>();
            for (int i = 0; i < 5; i++) old.Add(LastLine(_services, "old" + i));
            Assert.That(old, Is.EqualTo(new[] { "16", "16", "16", "16", "0" }), "the newer mod's markers do not count against them");
            host.UnloadAll();
        }

        // ---- ttl (item 2) -----------------------------------------------------------------------------------------

        [Test]
        public void Api62PingsFadeOverTheirLastSecondAndGo()
        {
            double now = 100;
            Write("pings", @"
                ffxu.map_markers.set('stays', { room = 1, x = 0, y = 0, z = 0, icon = 'waypoint' })
                ffxu.map_markers.set('ping', { room = 1, x = 1, y = 0, z = 0, icon = 'ping', ttl = 5 })
                ffxu.on('update', function()
                    local names = {}
                    for i, r in ipairs(ffxu.map_markers.list()) do names[i] = r.id .. ':' .. tostring(r.ttl) end
                    ffxu.log(table.concat(names, ' '))
                end)
            ", Toml("pings", 62));
            var host = new ModHost(_services, _state, null, () => now);
            host.LoadAll(_dir);
            Assert.That(host.Find("pings").Running, Is.True, host.Find("pings").Error);
            _state.Map = 1;

            Assert.That(host.Markers.Find("pings", "ping").Marker.Pulses, Is.True, "one with a ttl has its ring");
            Assert.That(host.Markers.Find("pings", "stays").Marker.Pulses, Is.False);
            Assert.That(PingAlpha(host), Is.EqualTo(255));
            now = 104;
            Assert.That(PingAlpha(host), Is.EqualTo(255), "whole until its last second");
            now = 104.5;
            Assert.That(PingAlpha(host), Is.EqualTo(127));
            now = 104.9;
            Assert.That(PingAlpha(host), Is.InRange(24, 26));
            host.BeginFrame();
            Assert.That(host.Markers.Markers.Count, Is.EqualTo(2));
            now = 105;
            Assert.That(PingAlpha(host), Is.EqualTo(-1), "gone from the map at once");
            host.BeginFrame();
            Assert.That(host.Markers.Markers.Count, Is.EqualTo(1), "and from the mod's markers on the next frame");
            host.Fire(ModEvent.Update);
            Assert.That(LastLine(_services, "pings"), Is.EqualTo("stays:nil"));
            now = 1e9;
            host.BeginFrame();
            Assert.That(host.Markers.Markers.Count, Is.EqualTo(1), "a marker without a ttl stays");
            host.UnloadAll();
        }

        private static int PingAlpha(ModHost host)
        {
            var list = new MapMarkerList(8);
            host.Markers.Collect(list);
            for (int i = 0; i < list.Count; i++) if (list[i].Look == MarkerKind.Ping) return list[i].Colour.a;
            return -1;
        }

        [Test]
        public void Api62SettingAMarkerAgainStartsItsTimeAgainAndAnExpiredOneFreesItsPlace()
        {
            double now = 0;
            Write("again", @"
                local function ping(id, ttl) return pcall(ffxu.map_markers.set, id, { room = 1, x = 0, y = 0, z = 0, icon = 'ping', ttl = ttl }) end
                ping('a', 2)
                for i = 1, 63 do ping('m' .. i, 2) end
                local full = ping('over', 2)
                ffxu.log(tostring(full))
                local step = 0
                ffxu.on('update', function()
                    step = step + 1
                    if step == 1 then ping('a', 2) end
                    if step == 2 then ffxu.log(#ffxu.map_markers.list(), ping('over', 2), ffxu.map_markers.remove('m1')) end
                    if step == 3 then ping('a', nil) end
                end)
            ", Toml("again", 62));
            var host = new ModHost(_services, _state, null, () => now);
            host.LoadAll(_dir);
            Assert.That(LastLine(_services, "again"), Is.EqualTo("false"), "64 held, the 65th refused");
            now = 1;
            host.Fire(ModEvent.Update); // a, again: until 3
            now = 2.5;
            host.Fire(ModEvent.Update); // no frame between: the calls themselves see that the others went
            Assert.That(LastLine(_services, "again"), Does.StartWith("1").And.Contain("true").And.EndsWith("false"));
            host.Fire(ModEvent.Update); // a without a ttl now stays
            now = 1000;
            host.BeginFrame();
            Assert.That(host.Markers.Markers.Count, Is.EqualTo(1));
            Assert.That(host.Markers.Markers[0].Id, Is.EqualTo("a"));
            host.UnloadAll();
        }

        [Test]
        public void Api62RefusesATtlThatIsNoTime()
        {
            Write("bad-ttl", @"
                local said = {}
                for _, ttl in ipairs({ 0, -1, 0/0, 1/0, '5', true }) do
                    local ok, why = pcall(ffxu.map_markers.set, 'm', { room = 1, x = 0, y = 0, z = 0, ttl = ttl })
                    said[#said + 1] = tostring(ok) .. (string.find(why, ""'ttl'"", 1, true) and '' or '?')
                end
                ffxu.log(table.concat(said, ' '))
            ", Toml("bad-ttl", 62));
            Write("old-ttl", "ffxu.map_markers.set('m', { room = 1, x = 0, y = 0, z = 0, ttl = 1 })", Toml("old-ttl", 37));
            double now = 0;
            var host = new ModHost(_services, _state, null, () => now);
            host.LoadAll(_dir);
            Assert.That(LastLine(_services, "bad-ttl"), Is.EqualTo("false false false false false false"));
            now = 50;
            host.BeginFrame();
            Assert.That(host.Markers.CountForMod("old-ttl"), Is.EqualTo(1), "an older mod's stray ttl means nothing, as before");
            host.UnloadAll();
        }
    }
}
