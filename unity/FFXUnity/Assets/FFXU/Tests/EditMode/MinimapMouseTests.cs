#nullable enable
using System.IO;
using FFXU.Runtime.RoomMap;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests.EditMode
{
    /// <summary>
    /// Owner 2026-12-15: "the minimap should be openable and closeable with the mouse". A left click on the minimap (or
    /// its name) opens the room map; the open map's Close button, or a click on the dimmed room outside its panel,
    /// closes it. A drag still orbits, and the press never reaches the game or click-to-move.
    /// </summary>
    public sealed class MinimapMouseTests
    {
        private GameObject? _go;
        private MapView? _previous;
        private MapView _view = null!;

        [SetUp]
        public void MakeView()
        {
            _previous = MapView.Instance;
            _go = new GameObject("MapView mouse test");
            _view = _go.AddComponent<MapView>();
        }

        [TearDown]
        public void DropView()
        {
            const System.Reflection.BindingFlags any = System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic
                | System.Reflection.BindingFlags.Static;
            typeof(MapView).GetProperty("Instance", any)!.SetValue(null, _previous);
            if (_go != null) Object.DestroyImmediate(_go);
        }

        [Test]
        public void AClickOnTheMinimapOpensTheMapAndTheCloseClickClosesIt()
        {
            var state = _view.State;
            _view.Decide(menu: false, available: true, open: true, close: false);
            Assert.That(state.HoldsGame, Is.True, "a click on the minimap opens the room map");
            state.Advance(MapOpenState.Duration * 2);
            Assert.That(state.Current, Is.EqualTo(MapOpenState.Phase.Open));
            _view.Decide(menu: false, available: true, open: false, close: true);
            Assert.That(state.Current, Is.EqualTo(MapOpenState.Phase.Closing), "the Close button or a click outside closes it");
        }

        [Test]
        public void AClickNeitherOpensUnderAMenuNorWithoutTheMap()
        {
            var state = _view.State;
            _view.Decide(menu: true, available: true, open: true, close: false);
            Assert.That(state.Active, Is.False, "an FFXU or Esc menu is up");
            _view.Decide(menu: false, available: false, open: true, close: false);
            Assert.That(state.Active, Is.False, "no map in this frame (a battle, an event, no control)");
        }

        [Test]
        public void ACloseClickOnAClosedMapDoesNothing()
        {
            _view.Decide(menu: false, available: true, open: false, close: true);
            Assert.That(_view.State.Active, Is.False);
            _view.ClickClose();
            _view.Decide(menu: false, available: true, open: false, close: false);
            Assert.That(_view.State.Active, Is.False);
        }

        [Test]
        public void TheMinimapTakesNoClicksWhileItIsNotShown()
        {
            // a fresh view has drawn no minimap: a click there must go on to the game and to click-to-move
            Assert.That(_view.MinimapClickable, Is.False);
            _view.ClickMinimap();
            Assert.That(MapView.ClaimsPress(new Vector2(10, 10)), Is.False);
        }

        [Test]
        public void OnlyAStillClickOutsideThePanelClosesIt()
        {
            var panel = new Rect(100, 50, 800, 500);
            Assert.That(MapView.IsOutsideClick(panel, new Vector2(40, 300), new Vector2(42, 303), 6), Is.True, "a click on the dimmed room");
            Assert.That(MapView.IsOutsideClick(panel, new Vector2(40, 300), new Vector2(80, 300), 6), Is.False, "a drag from outside orbits");
            Assert.That(MapView.IsOutsideClick(panel, new Vector2(500, 300), new Vector2(500, 300), 6), Is.False, "a click on the map itself");
            Assert.That(MapView.IsOutsideClick(panel, new Vector2(40, 300), new Vector2(150, 300), 200), Is.False, "released over the panel");
        }

        [Test]
        public void TheMinimapAndTheFootAreWiredForTheMouse()
        {
            // EditMode has no game UI document to build the map's elements, so the wiring is read from the source
            string src = File.ReadAllText("Assets/FFXU/Runtime/Map/MapView.cs");
            Assert.That(src, Does.Contain("_corner.RegisterCallback<PointerDownEvent>(OnMinimapPointerDown)"));
            Assert.That(src, Does.Contain("_pill.RegisterCallback<PointerDownEvent>(OnMinimapPointerDown)"));
            Assert.That(src, Does.Contain("new Button(ClickClose)"), "the foot's M Close is a button");
            Assert.That(src, Does.Not.Contain("Hint(hints, \"M\", \"Close\")"), "the old Close hint was text only");
            string input = File.ReadAllText("Assets/FFXU/Runtime/GameInput.cs");
            Assert.That(input, Does.Contain("RoomMap.MapView.ClaimsPress("), "the game's mouse poll leaves the minimap's press alone");
            string uss = File.ReadAllText("Assets/FFXU/Runtime/Map/Resources/ffxu-map.uss");
            Assert.That(uss, Does.Contain("Button.map-close"));
        }
    }
}
