// FFXU (lane B540, ui-fixes-7): real UI Toolkit Yoga layout tests for the shared Settings slider
// (PcMenuSlider): the handle is centred on the track, the filled part ends at the handle's centre, the track is
// thick enough to read, the hover/selected/drag states differ, every slider on every Settings page uses the one
// shared class, and no other value slider exists in the runtime.
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using FFXU.Runtime;
using FFXU.Runtime.Looks;
using FFXU.Runtime.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;
using FontAsset = UnityEngine.TextCore.Text.FontAsset;

namespace FFXU.Tests
{
    public sealed class PcMenuSliderLayoutTests
    {
        private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        private GameObject? _hostGo;
        private PauseView? _view;

        [SetUp]
        public void SetUp()
        {
            LiveLook.ResetForTest(classic: false, pinned: false);
            _hostGo = new GameObject("slider layout test");
            var ui = _hostGo.AddComponent<Ui>();
            _view = new PauseView(new VisualElement(), ui);
            _view.OpenForTest();
            _view.Options.SuppressSaveForTest = true;
        }

        [TearDown]
        public void TearDown()
        {
            _view?.Dispose();
            _view = null;
            if (_hostGo != null) UnityEngine.Object.DestroyImmediate(_hostGo);
        }

        private sealed class MenuPanel : IDisposable
        {
            private readonly ScriptableObject _owner;
            private readonly object _panel;
            private readonly object _updater;
            private readonly MethodInfo _updatePhase;
            private readonly object _phaseStyles, _phaseLayout, _phaseTransform;
            private readonly FontAsset? _font;

            internal readonly VisualElement Root;

            internal MenuPanel(int width, int height)
            {
                _owner = ScriptableObject.CreateInstance<PanelSettings>();
                var uiAsm = typeof(VisualElement).Assembly;
                var panelType = uiAsm.GetType("UnityEngine.UIElements.Panel");
                var create = panelType!.GetMethod("CreateEditorPanel", Any, null, new[] { typeof(ScriptableObject) }, null);
                _panel = create!.Invoke(null, new object[] { _owner })!;
                var phaseType = uiAsm.GetType("UnityEngine.UIElements.VisualTreeUpdatePhase")!;
                _updater = _panel.GetType().GetField("m_VisualTreeUpdater", Any)!.GetValue(_panel)!;
                _updatePhase = _updater.GetType().GetMethod("UpdateVisualTreePhase", Any, null, new[] { phaseType }, null)!;
                _phaseStyles = Enum.Parse(phaseType, "Styles");
                _phaseLayout = Enum.Parse(phaseType, "Layout");
                _phaseTransform = Enum.Parse(phaseType, "TransformClip");

                Root = (VisualElement)_panel.GetType().GetProperty("visualTree", Any)!.GetValue(_panel)!;
                Root.AddToClassList("ui-game");
                Root.style.width = width;
                Root.style.height = height;
                var theme = Resources.Load<ThemeStyleSheet>("GameUiTheme");
                if (theme != null) Root.styleSheets.Add(theme);
                var ffxu = Resources.Load<StyleSheet>("ffxu");
                if (ffxu != null) Root.styleSheets.Add(ffxu);
                var pcMenu = Resources.Load<StyleSheet>("pc-menu");
                Assert.That(pcMenu, Is.Not.Null, "pc-menu stylesheet missing");
                Root.styleSheets.Add(pcMenu!);
                var font = Resources.Load<Font>("Lato-Regular");
                if (font != null)
                {
                    _font = FontAsset.CreateFontAsset(font);
                    if (_font != null)
                        Root.style.unityFontDefinition = new StyleFontDefinition(FontDefinition.FromSDFFont(_font));
                }
            }

            internal void Layout()
            {
                for (int pass = 0; pass < 3; pass++)
                {
                    _updatePhase.Invoke(_updater, new[] { _phaseStyles });
                    _updatePhase.Invoke(_updater, new[] { _phaseLayout });
                    _updatePhase.Invoke(_updater, new[] { _phaseTransform });
                }
            }

            public void Dispose()
            {
                (_panel as IDisposable)?.Dispose();
                TextCoreTestFonts.Destroy(_font);
                if (_owner != null) UnityEngine.Object.DestroyImmediate(_owner);
            }
        }

        private static bool IsShown(VisualElement element)
        {
            for (VisualElement? e = element; e != null; e = e.parent)
                if (e.resolvedStyle.display == DisplayStyle.None) return false;
            return true;
        }

        // What a slider must look like, wherever it is: a round handle sitting ON the track (its centre within 1 px
        // of the track's centre line), the filled part ending at the handle's centre, a track thick enough to read.
        private static void AssertSliderGeometry(PcMenuSlider slider, string ctx)
        {
            Rect s = slider.worldBound;
            Rect track = slider.TrackForTest.worldBound;
            Rect dot = slider.KnobDotForTest.worldBound;
            Rect fill = slider.FillForTest.worldBound;
            float pos = slider.Position;

            Assert.That(s.width, Is.GreaterThan(60f), $"{ctx}: slider not laid out ({s})");
            Assert.That(track.height, Is.GreaterThanOrEqualTo(8f), $"{ctx}: track too thin to read ({track})");
            Assert.That(dot.height, Is.GreaterThan(track.height),
                $"{ctx}: the handle is not taller than the track ({dot} on {track})");
            Assert.That(Mathf.Abs(dot.center.y - track.center.y), Is.LessThanOrEqualTo(1f),
                $"{ctx}: handle centre {dot.center.y:F2} is not on the track's centre line {track.center.y:F2}");
            Assert.That(dot.yMin, Is.GreaterThanOrEqualTo(s.yMin - 0.5f), $"{ctx}: handle above the slider ({dot}, {s})");
            Assert.That(dot.yMax, Is.LessThanOrEqualTo(s.yMax + 0.5f), $"{ctx}: handle below the slider ({dot}, {s})");
            Assert.That(track.xMin, Is.GreaterThanOrEqualTo(s.xMin - 0.5f), $"{ctx}: track left of the slider");
            Assert.That(track.xMax, Is.LessThanOrEqualTo(s.xMax + 0.5f), $"{ctx}: track right of the slider");

            float wantX = s.xMin + PcMenuSlider.KnobSize / 2f + pos * (s.width - PcMenuSlider.KnobSize);
            Assert.That(Mathf.Abs(dot.center.x - wantX), Is.LessThanOrEqualTo(1f),
                $"{ctx}: handle centre {dot.center.x:F2} is not at {wantX:F2} for {pos:0.00}");
            Assert.That(Mathf.Abs(fill.xMax - dot.center.x), Is.LessThanOrEqualTo(1.01f),
                $"{ctx}: filled part ends at {fill.xMax:F2}, the handle's centre is at {dot.center.x:F2}");
            Assert.That(fill.xMin, Is.GreaterThanOrEqualTo(track.xMin - 0.5f), $"{ctx}: fill left of the track");
            Assert.That(fill.yMin, Is.GreaterThanOrEqualTo(track.yMin - 0.5f), $"{ctx}: fill above the track");
            Assert.That(fill.yMax, Is.LessThanOrEqualTo(track.yMax + 0.5f), $"{ctx}: fill below the track");
        }

        [Test]
        public void HandleIsCentredOnTheTrackAndFillEndsAtTheHandle()
        {
            using var panel = new MenuPanel(900, 300);
            foreach (float width in new[] { 240f, 420f, 640f })
            {
                var row = new VisualElement();
                row.style.width = width;
                panel.Root.Add(row);
                var slider = new PcMenuSlider();
                row.Add(slider);
                panel.Layout();
                foreach (float pos in new[] { 0f, 0.01f, 0.25f, 0.5f, 0.85f, 0.99f, 1f })
                {
                    slider.SetPosition(pos);
                    panel.Layout();
                    AssertSliderGeometry(slider, $"width {width} position {pos}");
                }
                panel.Root.Remove(row);
            }
        }

        [Test]
        public void HoverSelectedAndDragStatesDiffer()
        {
            using var panel = new MenuPanel(900, 300);
            var row = new VisualElement();
            row.AddToClassList("pc-setting");
            row.style.width = 420f;
            panel.Root.Add(row);
            var slider = new PcMenuSlider();
            row.Add(slider);
            slider.SetPosition(0.4f);
            panel.Layout();

            Color rest = slider.KnobDotForTest.resolvedStyle.backgroundColor;
            Assert.That(ColorDistance(rest, new Color(0.945f, 0.914f, 0.804f)), Is.LessThan(0.04f),
                $"the handle at rest is not the light fill colour ({rest})");

            row.AddToClassList("ui-row-selected");
            panel.Layout();
            Color selected = slider.KnobDotForTest.resolvedStyle.backgroundColor;
            Assert.That(ColorDistance(selected, new Color(0.953f, 0.780f, 0.529f)), Is.LessThan(0.04f),
                $"the selected row's handle is not gold ({selected})");
            Assert.That(ColorDistance(selected, rest), Is.GreaterThan(0.1f), "selected state equals the rest state");
            row.RemoveFromClassList("ui-row-selected");

            slider.PressForTest();
            panel.Layout();
            Color dragging = slider.KnobDotForTest.resolvedStyle.backgroundColor;
            Assert.That(ColorDistance(dragging, new Color(0.953f, 0.780f, 0.529f)), Is.LessThan(0.04f),
                $"the dragged handle is not gold ({dragging})");
            Assert.That(ColorDistance(dragging, rest), Is.GreaterThan(0.1f), "drag state equals the rest state");
            slider.Release();
            panel.Layout();
            Assert.That(ColorDistance(slider.KnobDotForTest.resolvedStyle.backgroundColor, rest), Is.LessThan(0.02f),
                "the handle did not return to its rest colour after the drag");
        }

        [TestCase(1920, 1080, 1.0f)]
        [TestCase(1024, 768, 1.0f)]
        public void EverySliderOnEverySettingsPageIsTheSharedOne(int width, int height, float uiScale)
        {
            InterfaceScale.WindowForTest = new Vector2Int(width, height);
            UserSettings.Current.UiScale = uiScale;
            float panelScale = InterfaceScale.Panel(uiScale, width, height);
            float ppu = InterfaceScale.PixelsPerUnit(width, height);
            int logicalW = Mathf.RoundToInt(width / (ppu * panelScale));
            int logicalH = Mathf.RoundToInt(height / (ppu * panelScale));

            using var panel = new MenuPanel(logicalW, logicalH);
            var go = new GameObject("slider page test");
            PauseView? view = null;
            try
            {
                var ui = go.AddComponent<Ui>();
                view = new PauseView(panel.Root, ui);
                view.OpenForTest();
                var options = view.Options;
                options.SuppressSaveForTest = true;
                options.Show(null, null);
                int total = 0;
                foreach (int page in new[] { OptionsPanel.AudioPage, OptionsPanel.InterfacePage })
                {
                    options.SetCategory(page);
                    view.FitShell();
                    panel.Layout();
                    var sliders = panel.Root.Query<PcMenuSlider>().ToList().Where(IsShown).ToList();
                    Assert.That(sliders.Count, Is.GreaterThanOrEqualTo(2),
                        $"page {page} at {width}x{height}: expected its sliders to be shown");
                    foreach (var slider in sliders)
                    {
                        // A real value in the middle of the range, and both ends: the row's own value is whatever
                        // the settings hold.
                        foreach (float pos in new[] { slider.Position, 0f, 0.5f, 1f })
                        {
                            slider.SetPosition(pos);
                            panel.Layout();
                            AssertSliderGeometry(slider, $"page {page} {width}x{height} position {pos}");
                        }
                    }
                    total += sliders.Count;
                }
                Assert.That(total, Is.GreaterThanOrEqualTo(8), "the Audio and Interface pages hold eight sliders together");
            }
            finally
            {
                view?.Dispose();
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void NoOtherValueSliderExistsInTheRuntime()
        {
            // The census: every value slider in FFXU is a PcMenuSlider (Settings › Audio and › Interface). Unity's
            // own Slider/SliderInt would bring Unity's dragger, which is not styled by pc-menu.uss.
            var offenders = new List<string>();
            foreach (string file in Directory.GetFiles("Assets/FFXU/Runtime", "*.cs", SearchOption.AllDirectories))
            {
                string text = File.ReadAllText(file);
                // Any "new Slider(" / "new SliderInt(" with an optional qualifier (UIElements.Slider).
                // The old pattern had no qualifier allowance: 'new UnityEngine.UIElements.Slider()' passed it.
                if (Regex.IsMatch(text, @"new\s+(?:[A-Za-z_][\w]*\s*\.\s*)*Slider(Int)?\s*\(")) offenders.Add(file);
            }
            Assert.That(offenders, Is.Empty, "Unity Slider/SliderInt constructed in runtime code: " + string.Join(", ", offenders));
        }

        /// <summary>The fields a Settings row opens in its value's place: Unity's own input box is near white, and so is the
        /// menu's text (seen live in lane mp-stage1-polish: a typed address nobody could read).</summary>
        [TestCase("Music", "80%")]
        [TestCase("Multiplayer relay", "ws://127.0.0.1:4000/ffxmp")]
        public void TheFieldARowOpensShowsWhatIsTyped(string row, string typed)
        {
            using var panel = new MenuPanel(1280, 720);
            var go = new GameObject("row field test");
            PauseView? view = null;
            try
            {
                view = new PauseView(panel.Root, go.AddComponent<Ui>());
                view.OpenForTest();
                var options = view.Options;
                options.SuppressSaveForTest = true;
                options.Show(null, null);
                bool relay = row != "Music";
                options.SetCategory(relay ? OptionsPanel.ModsPageIndex : OptionsPanel.AudioPage);
                if (relay) options.RelayRowForTest.Open();
                else options.AudioRowForTest(row).Slider.OpenEntry();
                var field = relay ? options.RelayRowForTest.Root.Q<TextField>() : options.AudioRowForTest(row).Slider.EntryForTest;
                field.SetValueWithoutNotify(typed);
                view.FitShell();
                panel.Layout();

                var input = field.Q(className: "unity-base-text-field__input");
                var text = input.Q<TextElement>();
                Assert.That(IsShown(text), Is.True, "the field is not shown");
                Color ink = text.resolvedStyle.color, box = input.resolvedStyle.backgroundColor;
                float line = text.MeasureTextSize(typed, 0f, VisualElement.MeasureMode.Undefined, 0f, VisualElement.MeasureMode.Undefined).y;
                string seen = $"{ink} on {box}, a line of {line:F1} in {input.contentRect.height:F1}";
                Assert.That(box.a, Is.EqualTo(1f).Within(0.01f), "the box is see-through: " + seen);
                Assert.That(Contrast(ink, box), Is.GreaterThanOrEqualTo(7.0), seen);
                Assert.That(input.contentRect.height, Is.GreaterThanOrEqualTo(line - 0.5f), seen);
            }
            finally
            {
                view?.Dispose();
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        private static double Contrast(Color a, Color b)
        {
            double Lin(float c) => c <= 0.04045f ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
            double Lum(Color c) => 0.2126 * Lin(c.r) + 0.7152 * Lin(c.g) + 0.0722 * Lin(c.b);
            double x = Lum(a), y = Lum(b);
            return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
        }

        private static float ColorDistance(Color a, Color b) =>
            Mathf.Max(Mathf.Abs(a.r - b.r), Mathf.Abs(a.g - b.g), Mathf.Abs(a.b - b.b));
    }
}
