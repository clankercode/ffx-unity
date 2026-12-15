// FFXU (lane B409, report-drag): EditMode tests for dragging the bug report box on a real panel. The box follows the
// pointer in panel units and stays on screen (in a smaller window too), a still click does nothing, the dim clears while
// it is dragged and stays light once it has moved, the field keeps its text and focus, the place is kept for the next
// open, and a move allocates nothing.
#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using FFXU.Runtime;
using FFXU.Runtime.Allocation;
using FFXU.Runtime.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TextCore.Text;
using UnityEngine.UIElements;
using TextElement = UnityEngine.UIElements.TextElement; // beside TextCore's, for the font

namespace FFXU.Tests
{
    [TestFixture]
    public sealed class BugReportDragTests
    {
        private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        private const string Dragging = "pc-report-dragging", Moved = "pc-report-moved";
        private const float Tolerance = 0.01f; // panel units

        private static string RuntimeFile(string relative) => Path.Combine(Application.dataPath, "FFXU", "Runtime", relative);

        // ---- the panel ----

        /// <summary>An editor panel laid out by hand with the game's styles, fonts and scale (the harness of the other layout
        /// checks: AnywhereLoadPopupTests, TriangleHeaderLayoutTests, ...), plus the mouse events a drag is made of.</summary>
        private sealed class LayoutHost : IDisposable
        {
            private readonly ScriptableObject _owner;
            private readonly object _panel;
            private readonly object _updater;
            private readonly MethodInfo _updatePhase;
            private readonly object _phaseStyles;
            private readonly object _phaseLayout;
            private readonly object _phaseTransform;
            private readonly object? _dispatcher;
            private readonly MethodInfo? _processEvents;
            private readonly PropertyInfo? _scaleProp;
            private readonly PropertyInfo? _pixelsPerPointProp;
            private readonly FontAsset? _font;

            internal readonly VisualElement Root;

            internal LayoutHost()
            {
                _owner = ScriptableObject.CreateInstance<PanelSettings>();
                var uiAsm = typeof(VisualElement).Assembly;
                var panelType = uiAsm.GetType("UnityEngine.UIElements.Panel");
                Assert.That(panelType, Is.Not.Null);
                var create = panelType!.GetMethod("CreateEditorPanel", Any, null, new[] { typeof(ScriptableObject) }, null);
                Assert.That(create, Is.Not.Null);
                _panel = create!.Invoke(null, new object[] { _owner })!;
                var basePanelType = _panel.GetType();
                var phaseType = uiAsm.GetType("UnityEngine.UIElements.VisualTreeUpdatePhase");
                _updater = basePanelType.GetField("m_VisualTreeUpdater", Any)!.GetValue(_panel)!;
                _updatePhase = _updater.GetType().GetMethod("UpdateVisualTreePhase", Any, null, new[] { phaseType! }, null)!;
                _phaseStyles = Enum.Parse(phaseType!, "Styles");
                _phaseLayout = Enum.Parse(phaseType!, "Layout");
                _phaseTransform = Enum.Parse(phaseType!, "TransformClip");
                _dispatcher = basePanelType.GetProperty("dispatcher", Any)?.GetValue(_panel);
                _processEvents = _dispatcher?.GetType().GetMethod("ProcessEventQueue", Any, null, Type.EmptyTypes, null);
                _scaleProp = basePanelType.GetProperty("scale", Any);
                _pixelsPerPointProp = basePanelType.GetProperty("pixelsPerPoint", Any);
                Root = (VisualElement)basePanelType.GetProperty("visualTree", Any)!.GetValue(_panel)!;
                Root.AddToClassList("ui-game");

                var theme = Resources.Load<ThemeStyleSheet>("GameUiTheme");
                if (theme != null) Root.styleSheets.Add(theme);
                var ffxu = Resources.Load<StyleSheet>("ffxu");
                if (ffxu != null) Root.styleSheets.Add(ffxu);

                var font = Resources.Load<Font>("Lato-Regular");
                if (font != null)
                {
                    _font = FontAsset.CreateFontAsset(font);
                    if (_font != null)
                        Root.style.unityFontDefinition = new StyleFontDefinition(FontDefinition.FromSDFFont(_font));
                }
            }

            /// <summary>The panel's size in its own units for a window of <paramref name="screenWidth"/> × <paramref name="screenHeight"/>
            /// at <paramref name="uiScale"/>: what the runtime panel's ScaleWithScreenSize (Expand) gives.</summary>
            internal void LayoutAt(int screenWidth, int screenHeight, float uiScale)
            {
                var reference = SafeArea.Reference(screenWidth, screenHeight);
                float k = Mathf.Min(screenWidth / (float)reference.x, screenHeight / (float)reference.y);
                float panelScale = InterfaceScale.Panel(uiScale, screenWidth, screenHeight);
                float pixelsPerUnit = k * panelScale;
                float logicalW = screenWidth / pixelsPerUnit;
                float logicalH = screenHeight / pixelsPerUnit;

                if (_scaleProp != null && _scaleProp.CanWrite) _scaleProp.SetValue(_panel, panelScale);
                if (_pixelsPerPointProp != null && _pixelsPerPointProp.CanWrite) _pixelsPerPointProp.SetValue(_panel, k);

                Root.style.width = logicalW;
                Root.style.height = logicalH;
                StepLayout();
            }

            /// <summary>Styles, layout, transforms and the events they queued, as the panel's update does.</summary>
            internal void StepLayout(int passes = 3)
            {
                for (int i = 0; i < passes; i++)
                {
                    _updatePhase.Invoke(_updater, new[] { _phaseStyles });
                    _updatePhase.Invoke(_updater, new[] { _phaseLayout });
                    _updatePhase.Invoke(_updater, new[] { _phaseTransform });
                    _processEvents?.Invoke(_dispatcher, null);
                }
            }

            /// <summary>
            /// How the runtime panel names a pointer (lane B409's review): the mouse 0 (<c>PointerId.mousePointerId</c>), a
            /// touch from 1, a pen after them, and no valid pointer -1 (<c>PointerId.invalidPointerId</c>), as
            /// <c>monodis</c> reads the class's constructor in the editor 6000.3 ships with. An event made from a Unity
            /// <see cref="Event"/>, as the checks and the self-check make theirs, is a mouse's: it carries the mouse's id.
            /// </summary>
            internal static int MousePointer => PointerId.mousePointerId;
            internal static int InvalidPointer => PointerId.invalidPointerId;
            internal static int TouchPointer => PointerId.touchPointerIdBase;

            private static Event Mouse(EventType type, Vector2 at) => new() { type = type, button = 0, mousePosition = at };

            /// <summary>A left button's press on <paramref name="target"/> (it bubbles to the box); answers the pointer's id.</summary>
            internal int Down(VisualElement target, Vector2 at)
            {
                using var evt = PointerDownEvent.GetPooled(Mouse(EventType.MouseDown, at));
                evt.target = target;
                target.SendEvent(evt);
                return evt.pointerId;
            }

            /// <summary>The same press, by the pointer <paramref name="pointerId"/> names (the player's own mouse: <see cref="MousePointer"/>).</summary>
            internal void DownAs(VisualElement target, Vector2 at, int pointerId) => Send(PointerDownEvent.GetPooled(Mouse(EventType.MouseDown, at)), target, pointerId);

            /// <summary>A move with the button held, to <paramref name="target"/>: while the box has the pointer, the panel sends it there.</summary>
            internal void Move(VisualElement target, Vector2 at)
            {
                using var evt = PointerMoveEvent.GetPooled(Mouse(EventType.MouseDrag, at));
                evt.target = target;
                target.SendEvent(evt);
            }

            internal void MoveAs(VisualElement target, Vector2 at, int pointerId) => Send(PointerMoveEvent.GetPooled(Mouse(EventType.MouseDrag, at)), target, pointerId);

            /// <summary>The left button's release, to <paramref name="target"/>.</summary>
            internal void Up(VisualElement target, Vector2 at)
            {
                using var evt = PointerUpEvent.GetPooled(Mouse(EventType.MouseUp, at));
                evt.target = target;
                target.SendEvent(evt);
            }

            internal void UpAs(VisualElement target, Vector2 at, int pointerId) => Send(PointerUpEvent.GetPooled(Mouse(EventType.MouseUp, at)), target, pointerId);

            /// <summary>The pointer's interaction is cancelled (the system took the pointer, a touch was cancelled), to <paramref name="target"/>.</summary>
            internal void CancelAs(VisualElement target, Vector2 at, int pointerId) => Send(PointerCancelEvent.GetPooled(), target, pointerId);

            /// <summary>
            /// Where a pointer event keeps its id: the runtime panel's dispatcher sets it from the device and nothing public
            /// does, so the field is taken by name, once for each kind of event (each has its own closed base type).
            /// </summary>
            private static readonly Dictionary<Type, FieldInfo?> PointerIdFields = new();
            private const string PointerIdName = "<pointerId>k__BackingField";

            private static FieldInfo? PointerIdFieldOf(EventBase evt)
            {
                var kind = evt.GetType();
                if (!PointerIdFields.TryGetValue(kind, out var field))
                {
                    for (var t = kind; t != null && t != typeof(EventBase); t = t.BaseType)
                    {
                        field = t.GetField(PointerIdName, Any);
                        if (field != null) break;
                    }
                    PointerIdFields[kind] = field;
                }
                return field;
            }

            private static void Send(EventBase evt, VisualElement target, int pointerId)
            {
                using (evt)
                {
                    var field = PointerIdFieldOf(evt);
                    Assert.That(field, Is.Not.Null, "a pointer event's id can be set as the runtime panel sets it");
                    field!.SetValue(evt, pointerId);
                    evt.target = target;
                    target.SendEvent(evt);
                }
            }

            /// <summary>A key down that types <paramref name="character"/>, to <paramref name="target"/>.</summary>
            internal void Key(VisualElement target, char character)
            {
                using var evt = KeyDownEvent.GetPooled(new Event { type = EventType.KeyDown, character = character, keyCode = KeyCode.None });
                evt.target = target;
                target.SendEvent(evt);
            }

            internal VisualElement? Focused => Root.panel.focusController.focusedElement as VisualElement;

            public void Dispose()
            {
                Root.Clear();
                // TextCore keeps every atlas texture that gained glyphs in a static queue, to Apply() when the next text is
                // laid out. Flush it before this font's textures go: left there, a destroyed one breaks the next test's first
                // text (MissingReferenceException), as the first run of these checks saw in its second test.
                typeof(FontAsset).GetMethod("UpdateFontAssetsInUpdateQueue", Any)?.Invoke(null, null);
                if (_font != null) UnityEngine.Object.DestroyImmediate(_font);
                if (_owner != null) UnityEngine.Object.DestroyImmediate(_owner);
            }
        }

        // ---- the box, up ----

        /// <summary>
        /// The bug report box up on a real panel at a window's size and UI scale. Awake and Update do not run in EditMode,
        /// so the box is brought up by its own code: Begin's state, then <c>Show</c>. Every event is followed by the panel's
        /// update, as a frame would.
        /// </summary>
        private sealed class OpenBox : IDisposable
        {
            private readonly LayoutHost _host;
            private readonly GameObject _owner;
            private int _width, _height;
            private float _scale;

            internal readonly BugReports Report;
            internal readonly VisualElement Box, Layer, Title, TitleRow, Note, Help;
            internal readonly TextField Input;
            internal readonly Button Save, Cancel;

            internal OpenBox(int width, int height, float uiScale)
            {
                _host = new LayoutHost();
                _owner = new GameObject("bug report drag test");
                Report = _owner.AddComponent<BugReports>();
                Box = Report.BuildForTest(_host.Root)!;
                Assert.That(Box, Is.Not.Null, "the box was built");
                Layer = Box.parent!;
                TitleRow = Box.Q(className: "pc-report-title-row") ?? Box.Q(className: "pc-report-title")!; // no row: the title itself
                Title = Box.Q(className: "pc-report-title")!;
                Note = Box.Q(className: "pc-report-note")!;
                Help = Box.Q(className: "pc-report-help")!;
                Input = Box.Q<TextField>("pc-report-input")!;
                Save = Box.Q<Button>("pc-report-save")!;
                Cancel = Box.Q<Button>("pc-report-cancel")!;
                _width = width; _height = height; _scale = uiScale;
                Reopen();
            }

            /// <summary>The box comes up at the window's size (lane B409: where it was left before, if it was).</summary>
            internal void Reopen()
            {
                var state = typeof(BugReports).GetField("_state", Any)!;
                state.SetValue(Report, Enum.Parse(state.FieldType, "Open"));
                typeof(BugReports).GetMethod("Show", Any)!.Invoke(Report, null);
                _host.LayoutAt(_width, _height, _scale);
            }

            /// <summary>Esc, or its button: the box goes.</summary>
            internal void Close()
            {
                typeof(BugReports).GetMethod("Cancel", Any)!.Invoke(Report, null);
                _host.StepLayout();
            }

            /// <summary>The window is resized, and the UI scale changed, with the box as it is.</summary>
            internal void Resize(int width, int height, float uiScale)
            {
                _width = width; _height = height; _scale = uiScale;
                _host.LayoutAt(width, height, uiScale);
            }

            /// <summary>Where the box is on the panel (its translate included), and the whole panel: what it must stay inside.</summary>
            internal Rect Place => Box.worldBound;
            internal Rect Screen => Layer.worldBound;
            internal VisualElement? Focused => _host.Focused;
            /// <summary>True while the panel's focus is the field's own: the panel answers the field itself, not the text inside it.</summary>
            internal bool FieldHasFocus => Focused is { } focused && (ReferenceEquals(focused, Input) || Input.Contains(focused));

            /// <summary>A press of the left button at <paramref name="at"/> (panel units), given to <paramref name="on"/>; answers the pointer's id.</summary>
            internal int Press(VisualElement on, Vector2 at)
            {
                int pointer = _host.Down(on, at);
                _host.StepLayout();
                return pointer;
            }

            /// <summary>A press on the middle of <paramref name="on"/> (part of the box, or the box itself).</summary>
            internal int Press(VisualElement on) => Press(on, on.worldBound.center);

            /// <summary>The held pointer goes to <paramref name="at"/>: the box's, as its capture sends it.</summary>
            internal void Move(Vector2 at)
            {
                _host.Move(Box, at);
                _host.StepLayout();
            }

            /// <summary>The pointer is let go at <paramref name="at"/> (wherever that is: inside the box or out).</summary>
            internal void Release(Vector2 at)
            {
                _host.Up(Box, at);
                _host.StepLayout();
            }

            /// <summary>A press on the middle of <paramref name="on"/>, moves in steps by <paramref name="by"/> panel units, and the release.</summary>
            internal void Drag(VisualElement on, Vector2 by)
            {
                var from = on.worldBound.center;
                Press(on);
                int steps = Mathf.Clamp(Mathf.CeilToInt(Mathf.Max(Mathf.Abs(by.x), Mathf.Abs(by.y)) / 20f), 1, 12);
                for (int i = 1; i <= steps; i++) Move(from + by * (i / (float)steps));
                Release(from + by);
            }

            /// <summary>
            /// A press, a move, a release or a cancel by the pointer <paramref name="pointerId"/> names, as the player's own
            /// events are (lane B409's review): the runtime panel's names differ from an event made from a Unity Event.
            /// </summary>
            internal void Pointer(string kind, VisualElement on, Vector2 at, int pointerId)
            {
                switch (kind)
                {
                    case "press": _host.DownAs(on, at, pointerId); break;
                    case "move": _host.MoveAs(on, at, pointerId); break;
                    case "release": _host.UpAs(on, at, pointerId); break;
                    default: _host.CancelAs(on, at, pointerId); break;
                }
                _host.StepLayout();
            }

            internal VisualElement? Pick(Vector2 at) => _host.Root.panel.Pick(at);
            internal LayoutHost Host => _host;

            /// <summary>Types <paramref name="text"/> to the focused element: a key down a character.</summary>
            internal void Type(string text)
            {
                var focused = Focused;
                Assert.That(focused, Is.Not.Null, "an element has the focus");
                VisualElement target = focused!.Q<TextElement>() ?? focused!;
                foreach (char ch in text) _host.Key(target, ch);
                _host.StepLayout();
            }

            public void Dispose()
            {
                if (_owner != null) UnityEngine.Object.DestroyImmediate(_owner);
                _host.Dispose();
            }
        }

        private static void Near(Vector2 actual, Vector2 expected, string what)
        {
            Assert.That(actual.x, Is.EqualTo(expected.x).Within(Tolerance), what + " (x)");
            Assert.That(actual.y, Is.EqualTo(expected.y).Within(Tolerance), what + " (y)");
        }

        private static void SameRect(Rect actual, Rect expected, string what)
        {
            Near(actual.min, expected.min, what);
            Assert.That(actual.width, Is.EqualTo(expected.width).Within(Tolerance), what + " (width)");
            Assert.That(actual.height, Is.EqualTo(expected.height).Within(Tolerance), what + " (height)");
        }

        private static void FullyOnScreen(OpenBox open, string what)
        {
            Rect place = open.Place, screen = open.Screen;
            Assert.That(place.xMin, Is.GreaterThanOrEqualTo(screen.xMin - Tolerance), what + ": its left");
            Assert.That(place.yMin, Is.GreaterThanOrEqualTo(screen.yMin - Tolerance), what + ": its top");
            Assert.That(place.xMax, Is.LessThanOrEqualTo(screen.xMax + Tolerance), what + ": its right");
            Assert.That(place.yMax, Is.LessThanOrEqualTo(screen.yMax + Tolerance), what + ": its bottom");
        }

        private static bool Has(OpenBox open, string className) => open.Layer.ClassListContains(className);

        // ---- the drag ----

        [TestCase(1920, 1080, 1.0f)]
        [TestCase(1920, 1080, 1.5f)]
        [TestCase(2560, 1080, 1.0f)]
        public void DraggingTheTitleMovesTheBoxByThePointerDeltaInPanelUnits(int width, int height, float uiScale)
        {
            using var open = new OpenBox(width, height, uiScale);
            Rect start = open.Place;
            Assert.That(start.width, Is.GreaterThan(100f), "the box is laid out");
            FullyOnScreen(open, "before");
            var from = open.TitleRow.worldBound.center;

            open.Press(open.TitleRow);
            // every step of the way the box is where the pointer put it: 1:1, in the panel's own units whatever the UI scale
            Vector2[] path = { new(30, 0), new(30, 20), new(80, 20), new(80, -25) };
            foreach (Vector2 by in path)
            {
                open.Move(from + by);
                SameRect(open.Place, new Rect(start.min + by, start.size), $"the box follows the pointer by {by}");
                Assert.That(Has(open, Dragging), Is.True, "the drag is on while the pointer is held and has moved");
                Assert.That(open.Layer.pickingMode, Is.EqualTo(PickingMode.Position), "the layer keeps presses from the game while the box is dragged");
            }
            open.Release(from + path[path.Length - 1]);
            SameRect(open.Place, new Rect(start.min + path[path.Length - 1], start.size), "the box stays where it was let go");
            Assert.That(Has(open, Dragging), Is.False, "the drag ended with the release");
            Assert.That(Has(open, Moved), Is.True, "the box counts as moved");
        }

        [TestCase(-1, -1)]
        [TestCase(1, -1)]
        [TestCase(-1, 1)]
        [TestCase(1, 1)]
        public void TheBoxStaysFullyOnScreenWhenDraggedPastAnEdge(int dx, int dy)
        {
            using var open = new OpenBox(1920, 1080, 1.0f);
            open.Drag(open.TitleRow, new Vector2(4000 * dx, 4000 * dy));
            FullyOnScreen(open, "dragged far " + (dx < 0 ? "left" : "right") + " and " + (dy < 0 ? "up" : "down"));
            Rect place = open.Place, screen = open.Screen;
            if (dx < 0) Assert.That(place.xMin, Is.EqualTo(screen.xMin).Within(Tolerance), "stopped at the left edge");
            else Assert.That(place.xMax, Is.EqualTo(screen.xMax).Within(Tolerance), "stopped at the right edge");
            if (dy < 0) Assert.That(place.yMin, Is.EqualTo(screen.yMin).Within(Tolerance), "stopped at the top edge");
            else Assert.That(place.yMax, Is.EqualTo(screen.yMax).Within(Tolerance), "stopped at the bottom edge");
        }

        [Test]
        public void TheNoteAndTheEmptyPanelAreaDragTheBoxToo()
        {
            using var open = new OpenBox(1920, 1080, 1.0f);
            Rect start = open.Place;
            open.Drag(open.Note, new Vector2(-40, 30));
            SameRect(open.Place, new Rect(start.min + new Vector2(-40, 30), start.size), "the note drags the box");
            Assert.That(Has(open, Moved), Is.True, "moved by the note");

            using var other = new OpenBox(1920, 1080, 1.0f);
            start = other.Place;
            // the box's own area, beside its content: its top-left padding, where no child lies
            var at = start.min + new Vector2(6, 6);
            int pointer = other.Press(other.Box, at);
            other.Move(at + new Vector2(50, 0));
            Assert.That(other.Box.HasPointerCapture(pointer), Is.True, "the box has the pointer");
            other.Release(at + new Vector2(50, 0));
            SameRect(other.Place, new Rect(start.min + new Vector2(50, 0), start.size), "the box's padding drags it");
            Assert.That(Has(other, Moved), Is.True, "moved by its padding");
        }

        [Test]
        public void AStillClickOnTheBoxMovesNothingAndKeepsTheFieldsFocusAndText()
        {
            using var open = new OpenBox(1920, 1080, 1.0f);
            var caret = open.Focused; // the panel answers the field itself for the text inside it
            Assert.That(open.FieldHasFocus, Is.True, "the box comes up with its field focused");
            const string text = "Nothing is wrong here.";
            open.Input.SetValueWithoutNotify(text);
            Rect start = open.Place;

            // a click on the title row, one on the note, one on the padding, and a press whose pointer only trembles
            foreach (var on in new VisualElement[] { open.TitleRow, open.Note, open.Box })
            {
                var at = ReferenceEquals(on, open.Box) ? start.min + new Vector2(6, 6) : on.worldBound.center;
                open.Press(on, at);
                open.Release(at);
                SameRect(open.Place, start, "a click on " + on.name + " moves nothing");
            }
            var tremble = open.TitleRow.worldBound.center;
            open.Press(open.TitleRow, tremble);
            open.Move(tremble + new Vector2(2, 1));
            open.Move(tremble + new Vector2(-1, 2));
            open.Release(tremble + new Vector2(-1, 2));
            SameRect(open.Place, start, "a press that only trembles is a click");
            Assert.That(Has(open, Moved) || Has(open, Dragging), Is.False, "no move: no light dim");
            Assert.That(open.Focused, Is.SameAs(caret), "the field keeps the focus");
            Assert.That(open.Report.TypedText, Is.EqualTo(text), "the field keeps its text");
        }

        [Test]
        public void AReleaseOutsideTheBoxOrALostCaptureEndsTheDrag()
        {
            using var open = new OpenBox(1920, 1080, 1.0f);
            Rect start = open.Place;

            // let go out there, far from the box: the drag ends there, and the box is still inside the window
            var from = open.TitleRow.worldBound.center;
            int pointer = open.Press(open.TitleRow);
            Assert.That(open.Box.HasPointerCapture(pointer), Is.True, "the box takes the pointer");
            open.Move(from + new Vector2(-500, 30));
            Assert.That(Has(open, Dragging), Is.True, "dragging");
            open.Release(from + new Vector2(-500, 30));
            Assert.That(open.Box.HasPointerCapture(pointer), Is.False, "the pointer is let go with the drag");
            Rect left = open.Place;
            FullyOnScreen(open, "let go outside");
            open.Move(from + new Vector2(-500, 300));
            SameRect(open.Place, left, "no drag after the release");
            Assert.That(Has(open, Dragging), Is.False, "no drag is on after the release");

            // the capture is lost (another view took the pointer): the drag ends with it
            from = open.TitleRow.worldBound.center;
            pointer = open.Press(open.TitleRow);
            open.Move(from + new Vector2(20, 20));
            Assert.That(Has(open, Dragging), Is.True, "dragging again");
            Rect soFar = open.Place;
            // the panel takes the capture from the box (as it does when another view takes the pointer); the box is told
            // at the end of the next pointer event, which comes to the same place: the box does not move with it
            open.Box.ReleasePointer(pointer);
            open.Move(from + new Vector2(20, 20));
            Assert.That(Has(open, Dragging), Is.False, "the lost capture ended the drag");
            open.Move(from + new Vector2(200, 200));
            SameRect(open.Place, soFar, "no drag after the lost capture");
        }

        [Test]
        public void TheFieldTheButtonsAndTheLayerOutsideTheBoxDoNotDragIt()
        {
            using var open = new OpenBox(1920, 1080, 1.0f);
            Rect start = open.Place;
            foreach (var on in new VisualElement[] { open.Input.Q<TextElement>()!, open.Save, open.Cancel })
            {
                open.Drag(on, new Vector2(120, 90));
                SameRect(open.Place, start, on.name + " does not drag the box");
                Assert.That(Has(open, Dragging) || Has(open, Moved), Is.False, on.name + " starts no drag");
            }
            // beside the box: the layer takes the press itself (the game never sees it), and the box stays
            var at = open.Screen.min + new Vector2(20, 20);
            Assert.That(start.Contains(at), Is.False, "a point of the layer beside the box");
            int pointer = open.Press(open.Layer, at);
            open.Move(at + new Vector2(200, 200));
            open.Release(at + new Vector2(200, 200));
            SameRect(open.Place, start, "the layer beside the box does not drag it");
            Assert.That(open.Box.HasPointerCapture(pointer), Is.False, "the box took no pointer");
            Assert.That(open.Layer.pickingMode, Is.EqualTo(PickingMode.Position), "the layer still takes presses while the box is up");
        }

        // ---- the dim, the grip ----

        private static string Rule(string uss, string selector)
        {
            var rule = Regex.Match(uss, Regex.Escape(selector) + @"\s*\{([^}]*)\}");
            Assert.That(rule.Success, Is.True, selector + " { … } in pc-menu.uss");
            return rule.Groups[1].Value;
        }

        private static float DimAlpha(string rule)
        {
            var alpha = Regex.Match(rule, @"background-color:\s*rgba\(\s*6\s*,\s*21\s*,\s*28\s*,\s*([0-9.]+)\s*\)");
            Assert.That(alpha.Success, Is.True, "the layer's dim colour: " + rule);
            return float.Parse(alpha.Groups[1].Value, CultureInfo.InvariantCulture);
        }

        private static float Number(string rule, string property)
        {
            var value = Regex.Match(rule, Regex.Escape(property) + @":\s*([0-9.]+)");
            Assert.That(value.Success, Is.True, property + " in: " + rule);
            return float.Parse(value.Groups[1].Value, CultureInfo.InvariantCulture);
        }

        [Test]
        public void TheDimClearsWhileTheBoxIsDraggedAndStaysLightOnceItHasMoved()
        {
            string uss = File.ReadAllText(Path.Combine(Application.dataPath, "FFXU/Runtime/UI/Resources/pc-menu.uss"));
            string rest = Rule(uss, ".pc-report-layer");
            string whileDragging = Rule(uss, ".pc-report-layer." + Dragging), after = Rule(uss, ".pc-report-layer." + Moved);
            Assert.That(DimAlpha(rest), Is.EqualTo(0.55f).Within(0.001f), "the dim under the box as it was");
            Assert.That(DimAlpha(whileDragging), Is.EqualTo(0f), "clear while the box is dragged: the game as the screenshot keeps it");
            Assert.That(DimAlpha(after), Is.InRange(0f, 0.2f), "light once the box has been moved");
            Assert.That(rest, Does.Contain("transition-property: background-color"), "the dim fades (and nothing else does)");
            float fadeMs = Number(rest, "transition-duration");
            Assert.That(fadeMs, Is.GreaterThanOrEqualTo(100f), "the fade takes about 0.15 s");
            Assert.That(fadeMs, Is.LessThanOrEqualTo(200f), "the fade takes about 0.15 s");

            using var open = new OpenBox(1920, 1080, 1.0f);
            Assert.That(open.Layer.resolvedStyle.backgroundColor.a, Is.EqualTo(0.55f).Within(0.01f), "the panel resolves the layer's dim");
            Assert.That(Has(open, Dragging) || Has(open, Moved), Is.False, "neither at first");

            var from = open.TitleRow.worldBound.center;
            open.Press(open.TitleRow);
            open.Move(from + new Vector2(40, 0));
            Assert.That(Has(open, Dragging), Is.True, "clear while dragging");
            Assert.That(Has(open, Moved), Is.False, "and not yet light");
            open.Release(from + new Vector2(40, 0));
            Assert.That(Has(open, Dragging), Is.False, "the clear dim goes with the release");
            Assert.That(Has(open, Moved), Is.True, "the light dim stays until the box closes");

            open.Close();
            Assert.That(Has(open, Dragging) || Has(open, Moved), Is.False, "the dim is the old one again once the box is closed");
        }

        [Test]
        public void TheTitleRowShowsAMoveCursorAndAGripBesideTheTitle()
        {
            string uss = File.ReadAllText(Path.Combine(Application.dataPath, "FFXU/Runtime/UI/Resources/pc-menu.uss"));
            Assert.That(Rule(uss, ".pc-report-title-row"), Does.Contain("cursor: move-arrow").And.Not.Contain("-unity-cursor"), "the title row's cursor says the box moves (a property Unity knows)");
            using var open = new OpenBox(1920, 1080, 1.0f);
            var row = open.Box.Q(className: "pc-report-title-row");
            Assert.That(row, Is.Not.Null, "a title row");
            Assert.That(open.Box.IndexOf(row!), Is.EqualTo(0), "the box's first row");
            Assert.That(open.Title.parent, Is.SameAs(row), "the title lies on it");
            Assert.That(row!.pickingMode, Is.EqualTo(PickingMode.Position), "the row takes the press itself, so its cursor shows over its whole width");
            Assert.That(row.worldBound.center.y, Is.EqualTo(open.Title.worldBound.center.y).Within(3f), "the title sits on the row");
            Assert.That(row.worldBound.xMax, Is.EqualTo(open.Place.xMax - 25f).Within(1.5f), "the row runs to the box's right padding");

            var grip = open.Box.Q("pc-report-grip"); // by name, as the box's code names it
            Assert.That(grip, Is.Not.Null, "a grip beside the title");
            Rect g = grip!.worldBound, title = open.Title.worldBound;
            Assert.That(g.width, Is.InRange(6f, 40f), "the grip is small");
            Assert.That(g.height, Is.InRange(6f, 24f), "the grip is small");
            Assert.That(g.xMin, Is.GreaterThanOrEqualTo(title.xMax), "right of the title's text");
            Assert.That(g.xMin, Is.LessThanOrEqualTo(title.xMax + 16f), "close to it");
            Assert.That(g.center.y, Is.EqualTo(title.center.y).Within(3f), "level with the title");
            Assert.That(grip.pickingMode, Is.EqualTo(PickingMode.Ignore), "a press on it is the row's (it drags)");
        }

        // ---- the field ----

        [Test]
        public void TheFieldKeepsItsFocusAndTextThroughADragAndTakesTypingRightAfter()
        {
            using var open = new OpenBox(1920, 1080, 1.0f);
            var caret = open.Focused;
            Assert.That(open.FieldHasFocus, Is.True, "the field has the focus before");
            const string text = "The dock flickers when the camera turns.";
            open.Input.SetValueWithoutNotify(text);
            open.Drag(open.TitleRow, new Vector2(-120, 60));
            Assert.That(open.Focused, Is.SameAs(caret), "the field still has the focus after the drag");
            Assert.That(open.Report.TypedText, Is.EqualTo(text), "and its text");

            open.Input.SetValueWithoutNotify("");
            open.Type("Typed after a drag.");
            Assert.That(open.Report.TypedText, Is.EqualTo("Typed after a drag."), "typing works right after a drag");
            Assert.That(open.Focused, Is.SameAs(caret), "and the field still has the focus");
        }

        [Test]
        public void TypingRightAfterADragKeepsTheReportsTextAndAddsWithoutAMoveOfTheCaret()
        {
            // as the live self-check does it (lane B409): the text is put in while the field has the focus, a still click, the drag
            using var open = new OpenBox(1920, 1080, 1.0f);
            const string text = "Self-check of the bug report: nothing is wrong here. The dock flickers when the camera turns.";
            const string typed = " (typed after the drag)";
            open.Input.SetValueWithoutNotify(text);
            open.Drag(open.TitleRow, Vector2.zero);
            open.Drag(open.TitleRow, new Vector2(120, 60));
            open.Type(typed);
            string got = open.Report.TypedText;
            Assert.That(got, Is.EqualTo(text + typed).Or.EqualTo(typed + text), $"the field reads '{got}'");
        }

        // ---- the place ----

        [Test]
        public void TheNextOpenStartsWhereTheBoxWasLeft()
        {
            using var open = new OpenBox(1920, 1080, 1.0f);
            Rect own = open.Place;
            open.Drag(open.TitleRow, new Vector2(-90, 60));
            Rect left = open.Place;
            Assert.That(left.min, Is.Not.EqualTo(own.min), "the box was moved");
            open.Close();
            open.Reopen();
            SameRect(open.Place, left, "the next open starts where the box was left");
        }

        [Test]
        public void TheKeptPlaceIsClampedWhenTheNextOpenHasASmallerWindow()
        {
            using var open = new OpenBox(1920, 1080, 1.0f);
            open.Drag(open.TitleRow, new Vector2(4000, 4000)); // the bottom right corner
            open.Close();
            open.Resize(1280, 720, 1.5f); // the next open finds a smaller window: a panel of 853 x 480
            open.Reopen();
            FullyOnScreen(open, "reopened in a smaller window");
            Assert.That(open.Place.xMax, Is.EqualTo(open.Screen.xMax).Within(Tolerance), "still at the right edge");
            Assert.That(open.Place.yMax, Is.EqualTo(open.Screen.yMax).Within(Tolerance), "still at the bottom edge");
        }

        [Test]
        public void ASmallerWindowKeepsAMovedBoxOnScreenAndAnUnmovedOneAtItsOwnPlace()
        {
            using var moved = new OpenBox(1920, 1080, 1.0f);
            moved.Drag(moved.TitleRow, new Vector2(300, 200));
            Rect was = moved.Place, room = moved.Screen;
            moved.Resize(1280, 720, 1.5f);
            FullyOnScreen(moved, "a moved box in a smaller window");
            Assert.That(Has(moved, Moved), Is.True, "still a moved box");
            // its place in the room the window leaves it is the same: as far along the free width and height as before
            float along = (was.xMin - room.xMin) / (room.width - was.width), down = (was.yMin - room.yMin) / (room.height - was.height);
            Rect now = moved.Place;
            Near(now.min, moved.Screen.min + new Vector2(along * (moved.Screen.width - now.width), down * (moved.Screen.height - now.height)),
                "the box keeps its place in the window's free range");

            using var own = new OpenBox(1920, 1080, 1.0f);
            own.Resize(1280, 720, 1.5f);
            FullyOnScreen(own, "an unmoved box in a smaller window");
            Near(own.Place.min, own.Screen.min + own.Box.layout.position, "an unmoved box is at its own place");
        }

        // ---- cost ----

        [Test]
        public void AMoveOfTheDraggedBoxAllocatesNothing()
        {
            using var open = new OpenBox(1920, 1080, 1.0f);
            var at = open.TitleRow.worldBound.center;
            open.Press(open.TitleRow);
            open.Move(at + new Vector2(40, 0)); // the drag is on
            Rect before = open.Place;
            var pointer = at + new Vector2(40, 0);
            Vector2 step = new(2, 1);
            int moves = 0;
            void MoveOnce()
            {
                moves++;
                open.Report.DragMoveForTest(pointer += step);
            }
            // the box's own move, each time it runs and forty times over (the panel's dispatch around it is the panel's)
            Allocations.None("a move of the dragged box", MoveOnce);
            long bytes = Allocations.LeastBytes(() =>
            {
                long from = AllocCounter.TotalBytes();
                for (int i = 0; i < 40; i++) MoveOnce();
                return AllocCounter.Since(from);
            });
            if (bytes >= 0) Assert.That(bytes, Is.EqualTo(0), "40 moves of the dragged box allocate nothing");
            else TestContext.WriteLine("AllocCounter cannot be read here: the moves were measured by the block count only");
            // the moves were made (a move allocates nothing by doing nothing): the box is as far along as they put it
            Rect after = open.Place;
            Assert.That(moves, Is.GreaterThanOrEqualTo(42), "the move ran at least twice, and forty times more");
            Assert.That(after.min.x, Is.EqualTo(before.min.x + moves * step.x).Within(Tolerance), "each move moved the box");
            Assert.That(after.min.y, Is.EqualTo(before.min.y + moves * step.y).Within(Tolerance), "each move moved the box");
            open.Release(pointer);
        }

        // ---- the self-check's own verdict ----

        /// <summary>Lane B409: the live self-check's verdict on its typing takes the text wherever the field's caret was. The
        /// check puts its text into the field itself and the field keeps its old caret (the headless player put the text at
        /// index 35, after the check's earlier typing), so "at the start or the end" said "did not reach" of a field that had
        /// taken every character (23 of 23 right after the drag).</summary>
        [Test]
        public void TheSelfChecksTypingVerdictTakesTheTextWhereverTheCaretWas()
        {
            const string was = "Self-check of the bug report: nothing is wrong here. The dock flickers when the camera turns.";
            const string typed = " (typed after the drag)";
            Assert.That(BugReports.SelfTestTookTyping(was.Insert(35, typed), was, typed), Is.True,
                "in the middle, as the headless player put it");
            Assert.That(BugReports.SelfTestTookTyping(typed + was, was, typed), Is.True, "at the start");
            Assert.That(BugReports.SelfTestTookTyping(was + typed, was, typed), Is.True, "at the end");
            Assert.That(BugReports.SelfTestTookTyping(was.Insert(35, typed).Insert(35 + typed.Length, typed), was, typed), Is.True,
                "typed again, after a first try that seemed to fail");
            Assert.That(BugReports.SelfTestTookTyping(was, was, typed), Is.False, "nothing typed");
            Assert.That(BugReports.SelfTestTookTyping(was.Remove(10, 5).Insert(35, typed), was, typed), Is.False, "text lost");
            Assert.That(BugReports.SelfTestTookTyping(was.Insert(35, typed) + "x", was, typed), Is.False, "something else changed");
            Assert.That(BugReports.SelfTestTookTyping(was, was, ""), Is.False, "nothing to type");
        }

        // ---- review (lane B409): the player's own pointer events, the panel's picking, the box closed mid-drag ----

        /// <summary>
        /// The drags of the panel's own pointers: the mouse's (id 0) and a touch's. A press, moves and a release by each
        /// move the box and end the drag; the panel taking the pointer ends it; a cancelled pointer ends it.
        /// </summary>
        [Test]
        public void DragsOfThePanelsOwnMouseAndTouchEventsEndWithTheirRelease()
        {
            int mouse = LayoutHost.MousePointer;

            using var open = new OpenBox(1920, 1080, 1.0f);
            Rect start = open.Place;
            var from = open.TitleRow.worldBound.center;
            open.Pointer("press", open.TitleRow, from, mouse);
            open.Pointer("move", open.Box, from + new Vector2(-60, 40), mouse);
            Assert.That(open.Report.Dragging, Is.True, "the mouse's drag is on");
            open.Pointer("release", open.Box, from + new Vector2(-60, 40), mouse);
            Assert.That(open.Report.Dragging, Is.False, "the mouse's release ends the drag");
            Assert.That(open.Box.HasPointerCapture(mouse), Is.False, "and lets the mouse go");
            Assert.That(Has(open, Dragging), Is.False, "the dim is not the drag's clear one");
            Assert.That(Has(open, Moved), Is.True, "the dim stays light: the box was moved");
            Rect left = open.Place;
            SameRect(left, new Rect(start.min + new Vector2(-60, 40), start.size), "the box is where the mouse left it");
            open.Pointer("move", open.Box, from + new Vector2(400, 300), mouse);
            SameRect(open.Place, left, "once let go, the box does not follow the mouse");

            // a second drag of the mouse starts where the box is now, and the panel taking the pointer ends it
            from = open.TitleRow.worldBound.center;
            open.Pointer("press", open.TitleRow, from, mouse);
            open.Pointer("move", open.Box, from + new Vector2(20, 0), mouse);
            Assert.That(open.Report.Dragging, Is.True, "a second drag of the mouse");
            left = open.Place;
            open.Box.ReleasePointer(mouse);
            open.Host.StepLayout();
            open.Pointer("move", open.Box, from + new Vector2(20, 0), mouse);
            Assert.That(open.Report.Dragging, Is.False, "the lost capture ends the mouse's drag");
            open.Pointer("move", open.Box, from + new Vector2(200, 200), mouse);
            SameRect(open.Place, left, "no move after the lost capture");

            // a cancelled pointer (the system took it) ends a drag the same way
            from = open.TitleRow.worldBound.center;
            open.Pointer("press", open.TitleRow, from, mouse);
            open.Pointer("move", open.Box, from + new Vector2(0, 30), mouse);
            Assert.That(open.Report.Dragging, Is.True, "dragging");
            left = open.Place;
            open.Pointer("cancel", open.Box, from + new Vector2(0, 30), mouse);
            Assert.That(open.Report.Dragging, Is.False, "a cancelled pointer ends the drag");
            open.Pointer("move", open.Box, from + new Vector2(0, 90), mouse);
            SameRect(open.Place, left, "no move after the cancelled pointer");

            // a touch: the same, by its own id
            int touch = LayoutHost.TouchPointer;
            from = open.TitleRow.worldBound.center;
            start = open.Place;
            open.Pointer("press", open.TitleRow, from, touch);
            Assert.That(open.Box.HasPointerCapture(touch), Is.True, "the box takes the touch");
            open.Pointer("move", open.Box, from + new Vector2(50, -20), touch);
            Assert.That(open.Report.Dragging, Is.True, "the touch's drag is on");
            open.Pointer("release", open.Box, from + new Vector2(50, -20), touch);
            Assert.That(open.Report.Dragging, Is.False, "the touch's release ends the drag");
            Assert.That(open.Box.HasPointerCapture(touch), Is.False, "and lets the touch go");
            SameRect(open.Place, new Rect(start.min + new Vector2(50, -20), start.size), "the box is where the touch left it");
        }

        /// <summary>
        /// The box names "no pointer pressed" by a name of its own, which is none of the panel's ids: the mouse's, a
        /// touch's, or the invalid pointer's. It was -1, the invalid pointer's own id, which an event made that way carries:
        /// a release or a lost capture of such an event then read as the end of a press that never was. No player path
        /// reaches it (the panel does not dispatch an event with the invalid id: <c>SendEvent</c> throws on one), so this
        /// is a name for a fact the code leaned on, not a bug fix.
        /// </summary>
        [Test]
        public void NoPointerPressedIsNamedByTheBoxAndIsNoPointerThePanelNames()
        {
            var none = typeof(BugReports).GetField("DragNoPointer", Any)?.GetRawConstantValue();
            TestContext.WriteLine($"pointer ids: the mouse {LayoutHost.MousePointer}, a touch {LayoutHost.TouchPointer}, "
                + $"invalid {LayoutHost.InvalidPointer}, the box's own none {none}");
            Assert.That(LayoutHost.InvalidPointer, Is.EqualTo(-1), "the panel's invalid id (the box once took it for no pointer pressed)");
            Assert.That(LayoutHost.MousePointer, Is.Not.EqualTo(LayoutHost.InvalidPointer), "the runtime panel's mouse id differs from an event's invalid id");
            Assert.That(none, Is.Not.Null, "the box has a name of its own for no pointer pressed");
            Assert.That(none, Is.Not.EqualTo(LayoutHost.MousePointer), "and it is not the mouse's id");
            Assert.That(none, Is.Not.EqualTo(LayoutHost.InvalidPointer), "nor the invalid id");
            Assert.That(none, Is.Not.EqualTo(LayoutHost.TouchPointer), "nor a touch's");

            // a press is still taken once only, and ended once
            using var open = new OpenBox(1280, 720, 1.0f);
            var at = open.TitleRow.worldBound.center;
            open.Pointer("press", open.TitleRow, at, LayoutHost.MousePointer);
            open.Pointer("release", open.Box, at, LayoutHost.MousePointer);
            open.Pointer("release", open.Box, at, LayoutHost.MousePointer);
            open.Pointer("cancel", open.Box, at, LayoutHost.MousePointer);
            Assert.That(open.Report.Dragging, Is.False, "nothing is dragged after the press is over");
            Assert.That(Has(open, Moved), Is.False, "nor counted as moved");
        }

        /// <summary>
        /// A press as the player makes it: the panel picks what lies under the pointer, and that is the event's target. The
        /// title's text, the grip and the row's empty end pick the row; the note's text the note; the box's padding the box;
        /// the field's text and the buttons themselves. Only the first three drag, and each of them leaves the focus where
        /// it was.
        /// </summary>
        [Test]
        public void APressWhereThePanelPicksItDragsOnlyFromTheHandles()
        {
            int mouse = LayoutHost.MousePointer;
            using var open = new OpenBox(1920, 1080, 1.0f);
            var grip = open.Box.Q("pc-report-grip")!;
            var field = open.Input.Q<TextElement>()!;
            Rect row = open.TitleRow.worldBound;
            var rowEnd = new Vector2(row.xMax - 3f, row.center.y); // the row's right end, right of the grip: no child lies there

            // what the panel picks, as the player's press finds it
            Assert.That(open.Pick(open.Title.worldBound.center), Is.SameAs(open.TitleRow), "the title's text: the row (the label takes no presses)");
            Assert.That(open.Pick(grip.worldBound.center), Is.SameAs(open.TitleRow), "the grip: the row");
            Assert.That(open.Pick(rowEnd), Is.SameAs(open.TitleRow), "the row's empty end: the row");
            Assert.That(open.Pick(open.Note.worldBound.center), Is.SameAs(open.Note), "the note's text: the note");
            Assert.That(open.Pick(open.Place.min + new Vector2(6, 6)), Is.SameAs(open.Box), "the box's padding: the box");
            Assert.That(open.Pick(field.worldBound.center), Is.SameAs(field), "the field's text: the field");
            Assert.That(open.Pick(open.Save.worldBound.center), Is.SameAs(open.Save), "Save: the button");
            Assert.That(open.Pick(open.Cancel.worldBound.center), Is.SameAs(open.Cancel), "Cancel: the button");

            // the handles, each pressed where it lies now (the box has moved since the one before)
            var caret = open.Focused;
            Assert.That(open.FieldHasFocus, Is.True, "the field has the focus before");
            Rect start = open.Place;
            foreach (string what in new[] { "the title's text", "the grip", "the row's end", "the note" })
            {
                Vector2 at = what switch
                {
                    "the title's text" => open.Title.worldBound.center,
                    "the grip" => grip.worldBound.center,
                    "the row's end" => new Vector2(open.TitleRow.worldBound.xMax - 3f, open.TitleRow.worldBound.center.y),
                    _ => open.Note.worldBound.center,
                };
                var target = open.Pick(at)!;
                Assert.That(target, Is.SameAs(what == "the note" ? open.Note : open.TitleRow), what + " picks its handle where it lies now");
                var by = new Vector2(30, 20);
                open.Pointer("press", target, at, mouse);
                open.Pointer("move", open.Box, at + by, mouse);
                open.Pointer("release", open.Box, at + by, mouse);
                start = new Rect(start.min + by, start.size);
                SameRect(open.Place, start, what + " drags the box");
                Assert.That(open.Focused, Is.SameAs(caret), what + " leaves the focus in the field");
            }

            // the field's text and Save: no drag, the box stays, and the field still takes typing
            // the field's text: a press there and a move while it is held drags nothing, and the box takes no pointer
            start = open.Place;
            var onField = field.worldBound.center;
            open.Pointer("press", open.Pick(onField)!, onField, mouse);
            open.Pointer("move", open.Box, onField + new Vector2(30, 20), mouse);
            open.Pointer("release", open.Box, onField + new Vector2(30, 20), mouse);
            SameRect(open.Place, start, "the field's text does not drag the box");
            Assert.That(open.Box.HasPointerCapture(mouse), Is.False, "the field's text gives the box no pointer");

            open.Input.SetValueWithoutNotify("");
            open.Type("Typed after the field's own press.");
            Assert.That(open.Input.text, Is.EqualTo("Typed after the field's own press."), "typing reaches the field after a press on it");

            // Save: pressed and let go on the button, a click: it is asked for once and the box does not drag. (A click
            // on a button takes the focus from the field, by the panel's own rule for a press; Save closes the box, so
            // nothing is typed after it.) A box of its own.
            using var saved = new OpenBox(1920, 1080, 1.0f);
            var onSave = saved.Save.worldBound.center;
            start = saved.Place;
            Assert.That(saved.Pick(onSave), Is.SameAs(saved.Save), "Save: the button");
            saved.Pointer("press", saved.Save, onSave, mouse);
            saved.Pointer("release", saved.Save, onSave, mouse);
            SameRect(saved.Place, start, "a click on Save does not drag the box");
            Assert.That(saved.Box.HasPointerCapture(mouse), Is.False, "Save gives the box no pointer");
            Assert.That(saved.Report.SaveAsked, Is.EqualTo(1), "Save was asked for once: by its own click");

            // Cancel's click closes the box, on a box of its own; the box does not drag on the way
            using var other = new OpenBox(1920, 1080, 1.0f);
            start = other.Place;
            var on = other.Cancel.worldBound.center;
            Assert.That(other.Pick(on), Is.SameAs(other.Cancel), "Cancel: the button");
            other.Pointer("press", other.Cancel, on, mouse);
            SameRect(other.Place, start, "Cancel's press does not drag the box");
            other.Pointer("release", other.Cancel, on, mouse);
            Assert.That(other.Report.CancelAsked, Is.EqualTo(1), "Cancel was asked for once: by its own click");
            Assert.That(other.Box.HasPointerCapture(mouse), Is.False, "Cancel gives the box no pointer");
        }

        /// <summary>Esc while the box is dragged: the drag ends with the box, the mouse is let go, and the next open has no
        /// drag on: the box stays put until it is pressed again.</summary>
        [Test]
        public void TheBoxClosedMidDragEndsTheDragAndTheNextOpenDoesNotFollowThePointer()
        {
            int mouse = LayoutHost.MousePointer;
            using var open = new OpenBox(1920, 1080, 1.0f);
            var from = open.TitleRow.worldBound.center;
            open.Pointer("press", open.TitleRow, from, mouse);
            open.Pointer("move", open.Box, from + new Vector2(-200, 60), mouse);
            Assert.That(open.Report.Dragging, Is.True, "dragging");
            open.Close();
            Assert.That(open.Report.Dragging, Is.False, "the drag ended with the box");
            Assert.That(open.Box.HasPointerCapture(mouse), Is.False, "the mouse is let go with the box");
            Assert.That(Has(open, Dragging) || Has(open, Moved), Is.False, "the layer's classes are the old ones");

            // closed: the window changes and the mouse goes on moving: nothing is looked at until the box is up again
            open.Resize(1280, 720, 1.5f);
            open.Pointer("move", open.Box, from + new Vector2(900, 700), mouse);
            open.Pointer("release", open.Box, from + new Vector2(900, 700), mouse);
            open.Reopen();
            Assert.That(open.Report.Dragging, Is.False, "no drag is on at the next open");
            FullyOnScreen(open, "reopened");
            Rect place = open.Place;
            open.Pointer("move", open.Box, open.TitleRow.worldBound.center + new Vector2(100, 100), mouse);
            SameRect(open.Place, place, "the next open's box does not follow the mouse until it is pressed");
            Assert.That(Has(open, Moved), Is.False, "nor counts as moved");

            // pressed again, it drags from where it is
            from = open.TitleRow.worldBound.center;
            open.Pointer("press", open.TitleRow, from, mouse);
            open.Pointer("move", open.Box, from + new Vector2(-20, 10), mouse);
            open.Pointer("release", open.Box, from + new Vector2(-20, 10), mouse);
            Near(open.Place.min, place.min + new Vector2(-20, 10), "pressed again, it drags");
            Assert.That(open.Report.Dragging, Is.False, "and its release ends it");
        }

        /// <summary>
        /// The window and the UI scale change while the box is up (before: between two opens only). A moved box goes on
        /// sitting wholly on screen at its place in the window's free range, at 16:9, 21:9 and 4:3 and at 85% to 150%,
        /// between two drags and in the middle of one.
        /// </summary>
        [Test]
        public void AWindowResizeOrAScaleChangeKeepsAMovedBoxOnScreenEvenMidDrag()
        {
            using var open = new OpenBox(1920, 1080, 1.0f);
            open.Drag(open.TitleRow, new Vector2(4000, 4000)); // the bottom right corner
            foreach (var (w, h, scale) in new[] { (1920, 1080, 1.5f), (1920, 1080, 0.85f), (1024, 768, 1.5f), (2560, 1080, 1.0f), (1280, 720, 1.5f) })
            {
                string at = $"{w}x{h} at {scale:F2}";
                open.Resize(w, h, scale);
                FullyOnScreen(open, at);
                Assert.That(Has(open, Moved), Is.True, "still a moved box at " + at);
                Assert.That(open.Place.xMax, Is.EqualTo(open.Screen.xMax).Within(Tolerance), "still at the right edge at " + at);
                Assert.That(open.Place.yMax, Is.EqualTo(open.Screen.yMax).Within(Tolerance), "still at the bottom edge at " + at);
            }

            // in the middle of a drag: the box is against the left edge when the window shrinks around it
            using var drag = new OpenBox(1920, 1080, 1.0f);
            var from = drag.TitleRow.worldBound.center;
            drag.Press(drag.TitleRow);
            drag.Move(from + new Vector2(-4000, 0));
            Assert.That(drag.Place.xMin, Is.EqualTo(drag.Screen.xMin).Within(Tolerance), "against the left edge");
            drag.Resize(1280, 720, 1.5f);
            FullyOnScreen(drag, "the window shrank mid-drag");
            Assert.That(drag.Place.xMin, Is.EqualTo(drag.Screen.xMin).Within(Tolerance), "still against the left edge");
            drag.Release(from + new Vector2(-4000, 0));
            Assert.That(Has(drag, Dragging), Is.False, "the drag ended");
            FullyOnScreen(drag, "after the release");
        }

        // ---- rules ----
        /// <summary>Lane B135's rule for the box, kept by its drag: only the field ever has the focus, so the drag's code never
        /// moves it (a click on the title, a drag, a lost capture: the field keeps the focus and its caret). Its one word to
        /// the panel's focus controller is "leave it" (<c>IgnoreEvent</c>), said on the way down, before the panel's own rule
        /// for a press (a press on what cannot take the focus takes it from what has it) can run.</summary>
        [Test]
        public void TheDragCodeNeverMovesTheFocus()
        {
            string source = File.ReadAllText(RuntimeFile(Path.Combine("Debug", "BugReports.cs")));
            const string begin = "// ---- lane B409: dragging the box";
            int start = source.IndexOf(begin, StringComparison.Ordinal);
            Assert.That(start, Is.GreaterThanOrEqualTo(0), "the drag's section in BugReports.cs");
            int end = source.IndexOf("// ---- close", start, StringComparison.Ordinal);
            Assert.That(end, Is.GreaterThan(start), "the drag's section ends where the close begins");
            string section = source.Substring(start, end - start);
            Assert.That(section, Does.Not.Contain(".Focus("), "the drag gives the focus to nothing");
            Assert.That(section, Does.Not.Contain(".Blur("), "the drag takes the focus from nothing");
            Assert.That(section, Does.Not.Contain("SwitchFocus"), "the drag switches no focus");
            Assert.That(section.Split("IgnoreEvent(").Length - 1, Is.EqualTo(1), "the drag's only word to the focus: leave it");
            Assert.That(source, Does.Contain("_box.RegisterCallback<PointerDownEvent>(BoxPressed, TrickleDown.TrickleDown)"),
                "the press is read on the way down, before the panel's rule for it");
        }
    }
}
