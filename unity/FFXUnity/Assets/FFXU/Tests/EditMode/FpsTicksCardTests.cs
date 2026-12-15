// FFXU (lane B408, review): the FPS card's size, header and clicks on a real UI Toolkit panel. EditMode has no
// game UI document, so the card comes from FpsHud.BuildCard and is laid out through the editor panel, as the menu
// header tests do (TriangleHeaderLayoutTests).
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using FFXU.Runtime;
using FFXU.Runtime.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    public sealed class FpsTicksCardTests
    {
        private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        private const float RowHeight = 17f;
        private static readonly Color32 TabActive = new Color32(241, 245, 250, 255);
        private static readonly Color32 TabIdle = new Color32(122, 130, 141, 255);
        private static readonly FieldInfo Withheld = typeof(GameInput).GetField("_withholdMouseMaskPending", Any)!;
        private static readonly PropertyInfo PressButton = typeof(PointerDownEvent).GetProperty("button", Any)!;

        [SetUp]
        public void CleanState()
        {
            FpsHud.ResetChoices();
            FpsHud.AttachForTest(null);
            Withheld.SetValue(null, 0);
        }

        [TearDown]
        public void RestoreState() => CleanState();

        /// <summary>An editor panel laid out like the HUD's: the shared reference units, and (unlike the game's
        /// menus) no Interface scale, which the FPS card's panel does not apply.</summary>
        private sealed class CardHost : IDisposable
        {
            private readonly ScriptableObject _owner;
            private readonly IDisposable _panel;
            private readonly object _updater, _styles, _layout, _transform, _dispatcher;
            private readonly MethodInfo _updatePhase, _processEvents;
            private readonly VisualElement _root, _safe;
            internal readonly FpsHud.CardParts Parts;

            internal CardHost(FpsHud.CardParts? parts = null)
            {
                Parts = parts ?? FpsHud.BuildCard();
                _owner = ScriptableObject.CreateInstance<PanelSettings>();
                var uiAsm = typeof(VisualElement).Assembly;
                var panelType = uiAsm.GetType("UnityEngine.UIElements.Panel")!;
                var panel = panelType.GetMethod("CreateEditorPanel", Any, null, new[] { typeof(ScriptableObject) }, null)!
                    .Invoke(null, new object[] { _owner })!;
                var panelKind = panel.GetType();
                _updater = panelKind.GetField("m_VisualTreeUpdater", Any)!.GetValue(panel)!;
                _panel = (IDisposable)panel;
                var phaseType = uiAsm.GetType("UnityEngine.UIElements.VisualTreeUpdatePhase")!;
                _updatePhase = _updater.GetType().GetMethod("UpdateVisualTreePhase", Any, null, new[] { phaseType }, null)!;
                _styles = Enum.Parse(phaseType, "Styles");
                _layout = Enum.Parse(phaseType, "Layout");
                _transform = Enum.Parse(phaseType, "TransformClip");
                _dispatcher = panelKind.GetProperty("dispatcher", Any)!.GetValue(panel)!;
                _processEvents = _dispatcher.GetType().GetMethod("ProcessEventQueue", Any, null, Type.EmptyTypes, null)!;

                _root = (VisualElement)panelKind.GetProperty("visualTree", Any)!.GetValue(panel)!;
                var theme = Resources.Load<ThemeStyleSheet>("StateOverlayTheme");
                if (theme != null) _root.styleSheets.Add(theme); // the HUD's panel theme
                _safe = SafeArea.Create(_root);
                _safe.Add(Parts.Root);
            }

            /// <summary>Lays the card out for a screen of this size (the panel scales the reference units to it).</summary>
            internal void Layout(int screenWidth, int screenHeight)
            {
                Vector2Int reference = SafeArea.Reference(screenWidth, screenHeight);
                float scale = Mathf.Min(screenWidth / (float)reference.x, screenHeight / (float)reference.y);
                float width = screenWidth / scale, height = screenHeight / scale;
                _root.style.width = width;
                _root.style.height = height;
                SafeArea.Place(_safe, width, height);
                for (int pass = 0; pass < 2; pass++) Flush();
            }

            internal void Flush()
            {
                _updatePhase.Invoke(_updater, new[] { _styles });
                _updatePhase.Invoke(_updater, new[] { _layout });
                _updatePhase.Invoke(_updater, new[] { _transform });
                _processEvents.Invoke(_dispatcher, null);
            }

            public void Dispose()
            {
                _panel.Dispose();
                UnityEngine.Object.DestroyImmediate(_owner);
            }
        }

        private static Vector2 Center(VisualElement element)
        {
            Vector3 c = element.worldBound.center;
            return new Vector2(c.x, c.y);
        }

        private static float TextWidth(Label label) =>
            label.MeasureTextSize(label.text, 0f, VisualElement.MeasureMode.Undefined, 0f, VisualElement.MeasureMode.Undefined).x;

        [TestCase(1920, 1080)]
        [TestCase(1280, 720)]
        [TestCase(2560, 1080)]
        public void TheCardIsStill107By32(int width, int height)
        {
            using var host = new CardHost();
            host.Layout(width, height);
            Rect card = host.Parts.Root.layout;
            Assert.That(card.width, Is.EqualTo(107f).Within(.01f));
            Assert.That(card.height, Is.EqualTo(32f).Within(.01f));
            Assert.That(card.xMin, Is.EqualTo(8f).Within(.01f), "8 units in from the left");
            Assert.That(card.yMin, Is.EqualTo(8f).Within(.01f), "and from the top");
            Assert.That(host.Parts.Row.layout.height, Is.EqualTo(RowHeight).Within(.01f), "the header row");
            Assert.That(host.Parts.Plot.layout.height, Is.EqualTo(12f).Within(.01f), "over the plot");
        }

        [Test]
        public void TheHeaderFitsInEveryView()
        {
            // The widest number and unit of each of the four views; the labels may not be squeezed (their text
            // would be cut), overlap, or run past the card, and the digits must stay inside the 17-high row.
            using var host = new CardHost();
            var parts = host.Parts;
            (string Readout, string Unit)[] views = { ("999", "FPS"), ("99.9", "MS"), ("999", "TK/S"), ("99", "MS/TK") };
            foreach (var (readout, unit) in views)
            {
                parts.Readout.text = readout;
                parts.Unit.text = unit;
                host.Layout(1920, 1080);
                string tag = $"{readout} {unit}";
                Rect row = parts.Row.layout; // the labels' own rects are in the row's space
                VisualElement? previous = null;
                foreach (Label label in new[] { parts.Readout, parts.Unit, parts.TabFps, parts.TabTicks })
                {
                    Rect box = label.layout;
                    string what = $"{tag}: '{label.text}'";
                    Assert.That(box.width, Is.GreaterThanOrEqualTo(TextWidth(label) - .5f), what + " is squeezed");
                    Assert.That(box.height, Is.GreaterThan(0f).And.LessThanOrEqualTo(RowHeight + 3f),
                        what + " is taller than the row (the ascent leaves ~3 units above the digits)");
                    Assert.That(box.xMin, Is.GreaterThanOrEqualTo((previous?.layout.xMax ?? 0f) - .01f), what + " overlaps");
                    Assert.That(box.xMax, Is.LessThanOrEqualTo(row.width + .01f), what + " runs past the card");
                    previous = label;
                }
                TestContext.WriteLine($"{tag}: readout {parts.Readout.layout.width:0.0}x{parts.Readout.layout.height:0.0}, " +
                    $"unit {parts.Unit.layout.width:0.0}, FPS tab {parts.TabFps.layout.width:0.0}, " +
                    $"TK/S tab {parts.TabTicks.layout.width:0.0}x{parts.TabTicks.layout.height:0.0}, row {row.width:0.0}");
            }
        }

        [Test]
        public void OnlyTheTabsAndThePlotTakeAClick()
        {
            // The brief: only the tabs and the plot are pickable, only while the card shows. The number and its
            // unit stay click-through, as the whole card was before B408.
            var parts = FpsHud.BuildCard();
            parts.Readout.text = "999"; // as after the card's first refresh (an empty label has no size)
            using var host = new CardHost(parts);
            host.Layout(1920, 1080);
            Assert.That(FpsHud.ClaimsAt(Center(parts.Plot)), Is.False, "no card is attached");
            FpsHud.AttachForTest(parts);
            foreach (var (pickable, name) in new[] { (parts.Plot, "plot"), (parts.TabFps, "FPS tab"), (parts.TabTicks, "TK/S tab") })
            {
                Assert.That(pickable.pickingMode, Is.EqualTo(PickingMode.Position), $"the {name} is pickable");
                Assert.That(FpsHud.ClaimsAt(Center(pickable)), Is.True, $"the {name} takes the press");
            }
            foreach (var (through, name) in new[]
                     {
                         (parts.Root, "card"), (parts.Row, "header row"), (parts.Readout, "number"), (parts.Unit, "unit"),
                     })
                Assert.That(through.pickingMode, Is.EqualTo(PickingMode.Ignore), $"the {name} is not pickable");
            Assert.That(FpsHud.ClaimsAt(Center(parts.Readout)), Is.False, "the number stays the game's click");
            Assert.That(FpsHud.ClaimsAt(Center(parts.Unit)), Is.False, "and so does its unit");
            Rect card = parts.Root.worldBound, plot = parts.Plot.worldBound; // panel space, like ClaimsAt's points
            foreach (Vector2 outside in new[]
            {
                new Vector2(card.xMin - 2, card.center.y), new Vector2(card.xMax + 2, card.center.y),
                new Vector2(card.center.x, card.yMin - 2), new Vector2(card.center.x, card.yMax + 2),
                new Vector2(plot.center.x, plot.yMax + 1),
            })
                Assert.That(FpsHud.ClaimsAt(outside), Is.False, $"{outside} is outside the pickable parts");
        }

        [Test]
        public void APressOnThePlotSwapsTheViewAndOnATabSelectsIt()
        {
            using var host = new CardHost();
            host.Layout(1920, 1080);
            var parts = host.Parts;
            FpsHud.AttachForTest(parts);

            Press(host, parts.Plot);
            Assert.That(FpsHud.ViewOf(FpsHud.HudTab.Fps), Is.EqualTo(FpsHud.HudView.Time), "a press on the plot swaps the view");
            Assert.That(LeftPressWithheld(), Is.True, "and the press is withheld from the game");

            Press(host, parts.TabTicks);
            Assert.That(FpsHud.Tab, Is.EqualTo(FpsHud.HudTab.Ticks), "a press on the TK/S tab selects it");
            Assert.That(FpsHud.ViewOf(FpsHud.HudTab.Ticks), Is.EqualTo(FpsHud.HudView.Rate), "that tab keeps its own view");

            Press(host, parts.TabFps);
            Assert.That(FpsHud.Tab, Is.EqualTo(FpsHud.HudTab.Fps));
            Assert.That(FpsHud.ViewOf(FpsHud.HudTab.Fps), Is.EqualTo(FpsHud.HudView.Time), "remembered for the session");

            int version = FpsHud.ChoiceVersion;
            Press(host, parts.TabFps);
            Assert.That(FpsHud.ChoiceVersion, Is.EqualTo(version), "the tab that is already active changes nothing");

            Withheld.SetValue(null, 0);
            Press(host, parts.Plot, button: 1);
            Assert.That(FpsHud.ChoiceVersion, Is.EqualTo(version), "a right press is not the card's");
            Assert.That(LeftPressWithheld(), Is.False, "and is not withheld");
        }

        [Test]
        public void TheHeaderFollowsAClickAtOnce()
        {
            // The header redraws its numbers 4 times a second; a click on a tab or the plot must not wait for that.
            var overlayObject = new GameObject("FpsOverlay for a test");
            try
            {
                FpsHud.InstallForTest(overlayObject.AddComponent<FpsOverlay>());
                var hud = overlayObject.GetComponent<FpsHud>();
                var parts = FpsHud.BuildCard();
                var type = typeof(FpsHud);
                type.GetField("_plot", Any)!.SetValue(hud, parts.Plot);
                type.GetField("_readout", Any)!.SetValue(hud, parts.Readout);
                type.GetField("_unit", Any)!.SetValue(hud, parts.Unit);
                type.GetField("_tabFps", Any)!.SetValue(hud, parts.TabFps);
                type.GetField("_tabTicks", Any)!.SetValue(hud, parts.TabTicks);
                var refresh = type.GetMethod("Refresh", Any)!;

                refresh.Invoke(hud, null); // the card's first reading: the session's defaults
                AssertHeader(parts, "0", "FPS", parts.TabFps);
                FpsHud.SelectTab(FpsHud.HudTab.Ticks);
                refresh.Invoke(hud, null); // the next display frame, well inside the quarter second
                AssertHeader(parts, "0", "TK/S", parts.TabTicks);
                FpsHud.SwapView();
                refresh.Invoke(hud, null);
                AssertHeader(parts, "99.9", "MS/TK", parts.TabTicks); // no rate yet: the clamped time (tenths)
                FpsHud.SelectTab(FpsHud.HudTab.Fps); // that tab kept its own view, the rate
                refresh.Invoke(hud, null);
                AssertHeader(parts, "0", "FPS", parts.TabFps);
                FpsHud.SwapView();
                refresh.Invoke(hud, null);
                AssertHeader(parts, "99.9", "MS", parts.TabFps); // no rate yet: the clamped frame time
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(overlayObject);
            }
        }

        [Test]
        public void ThePollAndClickToMoveAskTheCardFirst()
        {
            // EditMode has no game mouse poll or click-to-move rig, so their wiring is read from the source.
            string input = File.ReadAllText("Assets/FFXU/Runtime/GameInput.cs");
            Assert.That(input, Does.Contain("FpsHud.ClaimsPress(physical.position.ReadValue())"),
                "the game's mouse poll leaves the card's press alone");
            string move = File.ReadAllText("Assets/FFXU/Runtime/Field/ClickToMove/ClickToMoveController.cs");
            Assert.That(move, Does.Contain("if (FpsHud.ClaimsPress(screenPos)) return true;"),
                "and click-to-move does not walk to it");
        }

        private static void AssertHeader(FpsHud.CardParts parts, string readout, string unit, Label active)
        {
            Assert.That(parts.Readout.text, Is.EqualTo(readout), "the number");
            Assert.That(parts.Unit.text, Is.EqualTo(unit), "the unit");
            foreach (Label tab in new[] { parts.TabFps, parts.TabTicks })
                Assert.That((Color32)tab.style.color.value, Is.EqualTo(ReferenceEquals(tab, active) ? TabActive : TabIdle),
                    $"the {tab.text} tab's colour");
        }

        private static bool LeftPressWithheld() => ((int)Withheld.GetValue(null)! & 1) != 0;

        private static void Press(CardHost host, VisualElement target, int button = 0)
        {
            var press = PointerDownEvent.GetPooled();
            PressButton.SetValue(press, button);
            press.target = target; // SendEvent only delivers to the event's target
            target.SendEvent(press);
            host.Flush();
        }
    }
}
