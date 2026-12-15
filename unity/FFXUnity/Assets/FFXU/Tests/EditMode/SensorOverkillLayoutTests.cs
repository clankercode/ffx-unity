// FFXU (lane B319, sensor-overkill): real UI Toolkit Yoga layout tests: the aiming Sensor box keeps its size
// from fiend to fiend whether or not the overkill line carries a number, and Scan's stat row stays in its column.
// Lane B387 adds the Scan window's X: a 28 px square at the top right of the window, in both looks.
#nullable enable
using System;
using System.Reflection;
using FFXU.Api;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.Battle;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;
using FontAsset = UnityEngine.TextCore.Text.FontAsset;

namespace FFXU.Tests
{
    public sealed class SensorOverkillLayoutTests
    {
        private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        /// <summary>
        /// An editor panel with the game's theme, the battle sheet and the game font, laid out on demand (the
        /// approach of <c>TriangleHeaderLayoutTests</c>, lane B293).
        /// </summary>
        private sealed class BattlePanel : IDisposable
        {
            private readonly ScriptableObject _owner;
            private readonly object _panel;
            private readonly object _updater;
            private readonly MethodInfo _updatePhase;
            private readonly object _phaseStyles, _phaseLayout, _phaseTransform;
            private readonly FontAsset? _font;

            internal readonly VisualElement Root;

            internal BattlePanel(int width, int height)
            {
                _owner = ScriptableObject.CreateInstance<PanelSettings>();
                var uiAsm = typeof(VisualElement).Assembly;
                var panelType = uiAsm.GetType("UnityEngine.UIElements.Panel");
                Assert.That(panelType, Is.Not.Null, "UnityEngine.UIElements.Panel type should exist");
                var create = panelType!.GetMethod("CreateEditorPanel", Any, null, new[] { typeof(ScriptableObject) }, null);
                Assert.That(create, Is.Not.Null, "Panel.CreateEditorPanel(ScriptableObject) should exist");
                var panel = create!.Invoke(null, new object[] { _owner })!;
                _panel = panel;
                var panelAsm = panel.GetType();
                var phaseType = uiAsm.GetType("UnityEngine.UIElements.VisualTreeUpdatePhase");
                Assert.That(phaseType, Is.Not.Null, "VisualTreeUpdatePhase enum should exist");
                var updaterField = panelAsm.GetField("m_VisualTreeUpdater", Any);
                Assert.That(updaterField, Is.Not.Null, "Panel.m_VisualTreeUpdater field should exist");
                _updater = updaterField!.GetValue(panel)!;
                _updatePhase = _updater.GetType().GetMethod("UpdateVisualTreePhase", Any, null, new[] { phaseType! }, null)!;
                Assert.That(_updatePhase, Is.Not.Null, "VisualTreeUpdater.UpdateVisualTreePhase(VisualTreeUpdatePhase) should exist");
                _phaseStyles = Enum.Parse(phaseType!, "Styles");
                _phaseLayout = Enum.Parse(phaseType!, "Layout");
                _phaseTransform = Enum.Parse(phaseType!, "TransformClip");

                Root = (VisualElement)panelAsm.GetProperty("visualTree", Any)!.GetValue(panel)!;
                Root.AddToClassList("ui-game");
                Root.style.width = width;
                Root.style.height = height;
                var theme = Resources.Load<ThemeStyleSheet>("GameUiTheme");
                if (theme != null) Root.styleSheets.Add(theme);
                var battle = Resources.Load<StyleSheet>("ffxu-battle");
                Assert.That(battle, Is.Not.Null, "the battle sheet is a resource");
                Root.styleSheets.Add(battle!);
                var font = Resources.Load<Font>("Lato-Regular");
                if (font != null)
                {
                    _font = FontAsset.CreateFontAsset(font);
                    if (_font != null)
                        Root.style.unityFontDefinition = new StyleFontDefinition(FontDefinition.FromSDFFont(_font));
                }
            }

            /// <summary>Styles, layout and clipping, twice, as a frame's panel update does.</summary>
            internal void Layout()
            {
                for (int pass = 0; pass < 2; pass++)
                {
                    _updatePhase.Invoke(_updater, new[] { _phaseStyles });
                    _updatePhase.Invoke(_updater, new[] { _phaseLayout });
                    _updatePhase.Invoke(_updater, new[] { _phaseTransform });
                }
            }

            public void Dispose()
            {
                if (_panel is IDisposable d) d.Dispose();
                if (_font != null) UnityEngine.Object.DestroyImmediate(_font);
                UnityEngine.Object.DestroyImmediate(_owner);
            }
        }

        /// <summary>The aiming help box as <c>BattleMenuView</c> builds it, at the party list's width (388).</summary>
        private static (VisualElement box, Label label, SensorView view) HelpBox(BattlePanel panel)
        {
            var box = new VisualElement { name = "battle-help-box", pickingMode = PickingMode.Ignore };
            box.AddToClassList("battle-help-box");
            var label = Ui.Label(box, "battle-help");
            var view = new SensorView(panel.Root, box, label, false);
            panel.Root.Add(box);
            box.style.left = 20;
            box.style.top = 20;
            box.style.width = 388;
            return (box, label, view);
        }

        /// <summary>Sensor info for one fiend: its overkill threshold, a battle with or without overkills, affinities.</summary>
        private static SensorState Info(int overkill, bool noOverkill = false, byte weak = 0, byte[]? help = null)
        {
            return new SensorState
            {
                Flags = SensorState.FlagInBattle | SensorState.FlagPartySensor | SensorState.FlagShowInfo
                    | SensorState.FlagShowHelp | SensorState.FlagHelpEnabled,
                TargetActor = 20,
                TargetHp = 1400,
                TargetMaxHp = 1800,
                TargetOverkill = overkill,
                NoOverkill = noOverkill,
                TargetWeak = weak,
                TargetHelp = help ?? Array.Empty<byte>(),
            };
        }

        private const string LongHelpText =
            "A fiend that is weak to fire and nothing else. Its Sensor help line runs over more than one line of the "
            + "box, as the game's help for a fiend often does, so the box has to grow past its smallest height. "
            + "The overkill line sits above everything else, whether it carries a number or not. "
            + "A fourth line makes sure of it.";

        [Test]
        public void SensorBoxKeepsItsWidthAndHeightWithAndWithoutAnOverkillNumber()
        {
            // the help text alone is taller than the box's smallest height (62 px), so a missing or doubled row shows
            var text = new UiText { DecodeOverrideForTest = (_, _) => LongHelpText };
            foreach (bool classic in new[] { false, true })
            {
                using var panel = new BattlePanel(1280, 720);
                var (box, _, view) = HelpBox(panel);
                view.SetClassic(classic);
                var tag = box.Q<Label>(className: "sensor-overkill-tag");
                var val = box.Q<Label>(className: "sensor-overkill-val");
                var row = box.Q(className: "sensor-overkill");

                // a fiend with a threshold, with affinities
                view.ClearTargetHelp();
                Assert.IsTrue(view.RenderTargetHelp(text, Info(1234, weak: SensorState.ElemFire)));
                panel.Layout();
                float height = box.layout.height, width = box.layout.width;
                Assert.AreEqual(388f, width, 0.01f, "the box is as wide as the command window, no wider");
                Assert.Greater(height, 62f, "the content is taller than the box's smallest height: the row would show");
                Assert.AreEqual(16f, tag.resolvedStyle.height, 0.01f, "the tag is one line high");
                Assert.AreEqual(16f, val.resolvedStyle.height, 0.01f, "the number is one line high");
                Assert.AreEqual(("Overkill", "1234"), (tag.text, val.text));

                // five digits neither wrap nor widen or change box height compared to a 4-digit threshold
                view.ClearTargetHelp();
                Assert.IsTrue(view.RenderTargetHelp(text, Info(99_999, weak: SensorState.ElemFire)));
                panel.Layout();
                Assert.AreEqual(height, box.layout.height, 0.01f, "a five-digit number is one line, same box height");
                Assert.AreEqual(width, box.layout.width, 0.01f, "a five-digit number does not widen the box");
                Assert.LessOrEqual(val.layout.xMax, box.layout.width, "the number ends inside the box");
                Assert.AreEqual("99999", val.text);

                // NO_OVERKILL or threshold 0 hides the overkill row so no blank gap appears above affinities/help,
                // while keeping the box width locked at 388
                view.ClearTargetHelp();
                Assert.IsTrue(view.RenderTargetHelp(text, Info(0, noOverkill: true, weak: SensorState.ElemFire)));
                panel.Layout();
                Assert.AreEqual(width, box.layout.width, 0.01f, "no number: the box keeps its width");
                Assert.Less(box.layout.height, height, "hiding the row removes its 20px height rather than leaving a blank gap");
                Assert.AreEqual(("", ""), (tag.text, val.text), "no line");
                Assert.AreEqual(DisplayStyle.None, row.style.display.value, "the row is hidden when there is no overkill");
            }
        }

        [Test]
        public void ScanStatRowHoldsStrMagicAndOverkillInItsColumn()
        {
            using var panel = new BattlePanel(1280, 720);
            var (box, label, view) = HelpBox(panel);
            var text = new UiText { DecodeOverrideForTest = (_, _) => "Dingo" };
            var s = new Snapshot { World = new World { Battle = true } };
            var st = new SensorState
            {
                Flags = SensorState.FlagInBattle | SensorState.FlagScanOpen,
                ScanActor = 20,
                ScanState = 4,
                ScanHp = 1400,
                ScanMaxHp = 1800,
                ScanStr = 255,
                ScanMag = 255,
                ScanOverkill = 99_999,
                ScanName = new byte[] { (byte)'D' },
            };
            view.RenderScan(s, text, st);
            panel.Layout();
            var stats = view.ScanPanel.Q(className: "scan-stats");
            var left = view.ScanPanel.Q(className: "scan-left");
            var statBoxes = view.ScanPanel.Query(className: "scan-stat").ToList();
            Assert.IsNotNull(stats);
            Assert.IsNotNull(left);
            Assert.AreEqual(3, statBoxes.Count);
            float leftInnerRight = left.worldBound.xMax - left.resolvedStyle.paddingRight - left.resolvedStyle.borderRightWidth;
            Assert.That(statBoxes[2].worldBound.xMax, Is.LessThanOrEqualTo(leftInnerRight + 0.5f),
                "STR 255, MAG 255 and a five-digit OVERKILL 99999 fit inside the left column without overflowing");
            Assert.AreEqual("Overkill 99999", view.ShownScanOverkill);

            st.ScanOverkill = 0;
            view.RenderScan(s, text, st);
            panel.Layout();
            Assert.That(statBoxes[1].worldBound.xMax, Is.LessThanOrEqualTo(leftInnerRight + 0.5f), "without the stat the row fits cleanly");
            Assert.AreEqual("", view.ShownScanOverkill);
            Assert.AreEqual("", label.text, "the Scan popup never writes into the aiming box's label");
        }

        /// <summary>
        /// Lane B387 (owner report 1204): the Scan window's X, laid out with the battle sheet as the player reads it.
        /// It is a 28 px square, the size of the other windows' X (B31), at the right end of the head row, the window's
        /// top row, in both looks, with its look's own rule applied; the name gives it room.
        /// </summary>
        [Test]
        public void ScanXIsA28PixelSquareAtTheTopRightOfTheWindowInBothLooks()
        {
            var text = new UiText { DecodeOverrideForTest = (_, _) => "Dingo" };
            foreach (bool classic in new[] { false, true })
            {
                using var panel = new BattlePanel(1280, 720);
                var (_, _, view) = HelpBox(panel);
                view.SetClassic(classic);
                var s = new Snapshot { World = new World { Battle = true } };
                var st = new SensorState
                {
                    Flags = SensorState.FlagInBattle | SensorState.FlagScanOpen,
                    ScanActor = 20,
                    ScanState = 4,
                    ScanName = new byte[] { (byte)'D' },
                };
                view.RenderScan(s, text, st);
                panel.Layout();
                var win = view.ScanPanel;
                var head = win.Q(className: "scan-head");
                // Ui.Label's second argument is a style class, so the name is looked up by its class
                var name = win.Q<Label>(className: "scan-name");
                var x = win.Q<Button>("scan-close");
                Assert.IsNotNull(head, "the head row");
                Assert.IsNotNull(name, "the name");
                Assert.IsNotNull(x, "the window has an X");
                Assert.AreEqual(classic, win.ClassListContains("scan-classic"), "the look asked for");

                // the sheet's rules reached the button (Unity's own parser read the sheet): its size, its corners
                Assert.AreEqual(28f, x.resolvedStyle.width, 0.01f, "28 px wide, a fair target for the mouse");
                Assert.AreEqual(28f, x.resolvedStyle.height, 0.01f, "28 px high");
                Assert.AreEqual(1f, x.resolvedStyle.borderTopWidth, 0.01f, "the X's own rule is applied");
                Assert.AreEqual(classic ? 0f : 4f, x.resolvedStyle.borderTopLeftRadius, 0.01f, "the rule of its look");

                // the last thing on the head row, flush with the row's right end: the top right of the window
                float winRight = win.worldBound.xMax - win.resolvedStyle.borderRightWidth - win.resolvedStyle.paddingRight;
                Assert.AreEqual(winRight, x.worldBound.xMax, 0.5f, "ends at the window's right edge, its padding aside");
                Assert.AreEqual(winRight - 28f, x.worldBound.xMin, 0.5f, "and takes the last 28 px of it");
                Assert.GreaterOrEqual(x.worldBound.yMin + 0.01f, head.worldBound.yMin, "inside the head row");
                Assert.LessOrEqual(x.worldBound.yMax, head.worldBound.yMax + 0.01f);
                Assert.Less(head.worldBound.yMin - win.worldBound.yMin, 40f, "the head row is the top of the window");
                Assert.Greater(name.worldBound.width, 200f, "the name keeps its room");
                Assert.LessOrEqual(name.worldBound.xMax, x.worldBound.xMin - 12f + 0.5f, "the name ends before the X");
            }
        }
    }
}
