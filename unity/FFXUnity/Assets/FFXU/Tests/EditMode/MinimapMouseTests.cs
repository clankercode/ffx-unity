#nullable enable
using System;
using System.IO;
using System.Reflection;
using FFXU.Runtime.RoomMap;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Tests.EditMode
{
    /// <summary>
    /// Owner 2026-12-15: "the minimap should be openable and closeable with the mouse". A left click on the minimap (or
    /// its name) opens the room map; the open map's Close button, or a click on the dimmed room outside its panel,
    /// closes it. A drag still orbits, and the press never reaches the game or click-to-move.
    /// </summary>
    public sealed class MinimapMouseTests
    {
        private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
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
            typeof(MapView).GetProperty("Instance", Any)!.SetValue(null, _previous);
            if (_go != null) UnityEngine.Object.DestroyImmediate(_go);
        }

        /// <summary>Sets one of the view's private frame inputs (the fields its click rule reads).</summary>
        private void Set(string field, object value)
        {
            var f = typeof(MapView).GetField(field, Any);
            Assert.That(f, Is.Not.Null, $"MapView.{field}");
            f!.SetValue(_view, value);
        }

        private object? Get(string field) => typeof(MapView).GetField(field, Any)!.GetValue(_view);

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
        public void TheMinimapTakesClicksOnlyWhereTheMapKeyWouldOpenTheMap()
        {
            // The map key opens the room map only while the player has control and FFXU's hotkeys are free
            // (FfxuKeys.PressedFree: no other screen owns the input, no text field has the keys, the window is
            // focused). A click on the minimap is counted the same way, so it never opens the room map under the
            // launcher, the operations menu or a text field, where M does nothing either.
            Set("_shown", 1f);
            Set("_available", true);
            Set("_inputFree", false);
            Assert.That(_view.MinimapClickable, Is.False, "another screen owns the input");
            _view.ClickMinimap();
            Assert.That(Get("_clickOpen"), Is.False, "so a click there is not the map's");
            Set("_inputFree", true);
            Set("_available", false);
            Assert.That(_view.MinimapClickable, Is.False, "the player has no control this frame: the map could not open");
            Set("_available", true);
            Assert.That(_view.MinimapClickable, Is.True, "shown at rest, the map closed, no menu, control and the input free");
            _view.ClickMinimap();
            Assert.That(Get("_clickOpen"), Is.True, "a click there opens the room map");
        }

        [Test]
        public void AnElementIsAskedAboutPointsInItsOwnSpace()
        {
            // UI Toolkit's pick asks an element's ContainsPoint for the point in the element's own space (counted from
            // its corner), not in the panel's. The minimap's round click target (below) is written on that rule, which
            // is shown here on a plain element: should an update change it, this fails first and says so.
            using var panel = new EditorPanel();
            var plain = Square(new VisualElement { pickingMode = PickingMode.Position }, 100, 100);
            panel.Root.Add(plain);
            panel.Layout();
            Assert.That(plain.worldBound, Is.EqualTo(new Rect(100, 100, 176, 176)), "laid out where it was put");
            Assert.That(plain.ContainsPoint(new Vector2(88, 88)), Is.True, "its centre, counted from its own corner");
            Assert.That(plain.ContainsPoint(new Vector2(188, 188)), Is.False, "the same centre as a panel point is not inside it");
            Assert.That(panel.Pick(new Vector2(104, 104)), Is.SameAs(plain), "a plain element is picked in the corners of its square too");
            Assert.That(panel.Pick(new Vector2(80, 80)), Is.Null, "and nothing is picked beside it");
        }

        [Test]
        public void AMinimapSquareTakesOnlyThePointsInsideItsCircle()
        {
            var square = new Rect(1720, 22, 176, 176); // the minimap of the default size, in its corner
            Assert.That(MapView.InCircle(square, new Vector2(1808, 110)), Is.True, "its centre");
            Assert.That(MapView.InCircle(square, new Vector2(1721, 110)), Is.True, "a point just inside its left edge");
            Assert.That(MapView.InCircle(square, new Vector2(1751, 43)), Is.True, "one just inside its upper-left arc");
            Assert.That(MapView.InCircle(square, new Vector2(1724, 26)), Is.False, "a corner of the square: 31 px beyond the circle");
            Assert.That(MapView.InCircle(square, new Vector2(1893, 194)), Is.False, "the corner across");
            Assert.That(MapView.InCircle(square, new Vector2(1700, 110)), Is.False, "a point beside the square");
            Assert.That(MapView.InCircle(new Rect(1720, 22, 0, 0), new Vector2(1720, 22)), Is.False, "a square never laid out");
        }

        [Test]
        public void TheMinimapTakesClicksInsideItsCircleOnly()
        {
            // The minimap is a circle drawn in a square (`MapSettings.Size` wide). Each square corner lies up to a
            // fifth of that width beyond the circle: a click there is a click on the room beside the minimap, which
            // must go on to the game as a click just outside the square does, not open the room map.
            var round = typeof(MapView).GetNestedType("MinimapTarget", Any);
            Assert.That(round, Is.Not.Null, "the minimap's click target has a round hit area");
            using var panel = new EditorPanel();
            var target = (VisualElement)Activator.CreateInstance(round!, nonPublic: true)!;
            target.pickingMode = PickingMode.Position;
            panel.Root.Add(Square(target, 1720, 22));
            panel.Layout();
            Assert.That(panel.Pick(new Vector2(1808, 110)), Is.SameAs(target), "the middle of the minimap is the minimap's");
            Assert.That(panel.Pick(new Vector2(1808, 23)), Is.SameAs(target), "as is a point just inside the top of its circle");
            Assert.That(panel.Pick(new Vector2(1721, 110)), Is.SameAs(target), "and one just inside its left");
            Assert.That(panel.Pick(new Vector2(1724, 26)), Is.Null, "the square's top-left corner is 31 px outside the circle");
            Assert.That(panel.Pick(new Vector2(1892, 26)), Is.Null, "nor is its top-right corner the minimap's");
            Assert.That(panel.Pick(new Vector2(1892, 194)), Is.Null, "nor its bottom-right corner");
            Assert.That(panel.Pick(new Vector2(1724, 194)), Is.Null, "nor its bottom-left corner");
            Assert.That(panel.Pick(new Vector2(1743, 175)), Is.Null, "nor a point 4 px outside the circle, inside its square");
        }

        /// <summary>Puts a 176 by 176 square (a minimap of the default size) at (<paramref name="x"/>, <paramref name="y"/>).</summary>
        private static VisualElement Square(VisualElement e, float x, float y)
        {
            e.style.position = Position.Absolute;
            e.style.left = x;
            e.style.top = y;
            e.style.width = MapSettings.DefaultSize;
            e.style.height = MapSettings.DefaultSize;
            return e;
        }

        /// <summary>
        /// An editor panel whose tree is laid out and picked by hand, as the battle results' tests do (lane B386):
        /// EditMode has no game UI document, and the map builds its elements only in a player.
        /// </summary>
        private sealed class EditorPanel : IDisposable
        {
            private readonly ScriptableObject _owner;
            private readonly object _panel;
            private readonly object _updater;
            private readonly MethodInfo _updatePhase;
            private readonly object _styles, _layout, _transform;
            internal readonly VisualElement Root;

            internal EditorPanel()
            {
                _owner = ScriptableObject.CreateInstance<PanelSettings>();
                var uiAsm = typeof(VisualElement).Assembly;
                var panelType = uiAsm.GetType("UnityEngine.UIElements.Panel")!;
                _panel = panelType.GetMethod("CreateEditorPanel", Any, null, new[] { typeof(ScriptableObject) }, null)!.Invoke(null, new object[] { _owner })!;
                var phaseType = uiAsm.GetType("UnityEngine.UIElements.VisualTreeUpdatePhase")!;
                _updater = _panel.GetType().GetField("m_VisualTreeUpdater", Any)!.GetValue(_panel)!;
                _updatePhase = _updater.GetType().GetMethod("UpdateVisualTreePhase", Any, null, new[] { phaseType }, null)!;
                _styles = Enum.Parse(phaseType, "Styles");
                _layout = Enum.Parse(phaseType, "Layout");
                _transform = Enum.Parse(phaseType, "TransformClip");
                Root = (VisualElement)panelType.GetProperty("visualTree", Any)!.GetValue(_panel)!;
                Root.pickingMode = PickingMode.Ignore; // as a game document's root: it is never what a click hits
                Root.style.width = 1920;
                Root.style.height = 1080;
            }

            internal void Layout()
            {
                for (int pass = 0; pass < 3; pass++)
                {
                    _updatePhase.Invoke(_updater, new[] { _styles });
                    _updatePhase.Invoke(_updater, new[] { _layout });
                    _updatePhase.Invoke(_updater, new[] { _transform });
                }
            }

            /// <summary>What a click at a panel point would hit.</summary>
            internal VisualElement? Pick(Vector2 at) => ((IPanel)_panel).Pick(at);

            public void Dispose()
            {
                if (_panel is IDisposable d) d.Dispose();
                UnityEngine.Object.DestroyImmediate(_owner);
            }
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
            Assert.That(src, Does.Contain("_corner = new MinimapTarget()"), "the minimap's square is the round click target");
            Assert.That(input, Does.Contain("RoomMap.MapView.ClaimsPress("), "the game's mouse poll leaves the minimap's press alone");
            Assert.That(src, Does.Contain("InCircle(me._corner!.worldBound, at)"), "and asks the same circle for it");
            string uss = File.ReadAllText("Assets/FFXU/Runtime/Map/Resources/ffxu-map.uss");
            Assert.That(uss, Does.Contain("Button.map-close"));
        }
    }
}
