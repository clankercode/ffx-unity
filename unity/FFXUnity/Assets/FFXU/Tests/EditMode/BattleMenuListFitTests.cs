// FFXU (lane B424, battle-ui-small): EditMode tests ensuring every battle command/item/magic/gear list keeps
// item counts and MP costs completely intact (never shrunk or ellipsized) and progressively fits long names
// (shrinking/squeezing and wrapping onto 2 compact lines) before any ellipsis truncation.
#nullable enable
using System;
using System.Collections.Generic;
using System.Reflection;
using FFXU.Api;
using FFXU.Interop;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.Battle;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TextCore.LowLevel;
using UnityEngine.TextCore.Text;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    public sealed class BattleMenuListFitTests
    {
        private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        /// <summary>
        /// A laid-out editor panel with the game's style sheets. With <paramref name="cjkFallbacks"/> (lane B441) the
        /// text font has the game's fallbacks for Japanese, Korean and Chinese, as <c>Ui.LoadCjkFonts</c> adds them.
        /// </summary>
        internal sealed class LayoutHost : IDisposable
        {
            private readonly ScriptableObject _owner;
            private readonly object _panel;
            private readonly object _updater;
            private readonly MethodInfo _updatePhase;
            private readonly object _phaseStyles, _phaseLayout, _phaseTransform;
            private readonly object? _dispatcher;
            private readonly MethodInfo? _processEvents;
            private readonly PropertyInfo? _scaleProp, _pixelsPerPointProp;
            private readonly FontAsset? _font;
            private readonly List<FontAsset> _fallbacks = new();

            internal readonly VisualElement Root;
            /// <summary>Whether a Japanese, Korean or Chinese family of the game's list is installed here.</summary>
            internal bool HasCjkFallbacks => _fallbacks.Count > 0;

            internal LayoutHost(bool cjkFallbacks = false)
            {
                _owner = ScriptableObject.CreateInstance<PanelSettings>();
                var uiAsm = typeof(VisualElement).Assembly;
                var panelType = uiAsm.GetType("UnityEngine.UIElements.Panel");
                Assert.That(panelType, Is.Not.Null);
                var create = panelType!.GetMethod("CreateEditorPanel", Any, null, new[] { typeof(ScriptableObject) }, null);
                Assert.That(create, Is.Not.Null);
                _panel = create!.Invoke(null, new object[] { _owner })!;
                var basePanelType = _panel.GetType();
                var phaseType = uiAsm.GetType("UnityEngine.UIElements.VisualTreeUpdatePhase")!;
                _updater = basePanelType.GetField("m_VisualTreeUpdater", Any)!.GetValue(_panel)!;
                _updatePhase = _updater.GetType().GetMethod("UpdateVisualTreePhase", Any, null, new[] { phaseType }, null)!;
                _phaseStyles = Enum.Parse(phaseType, "Styles");
                _phaseLayout = Enum.Parse(phaseType, "Layout");
                _phaseTransform = Enum.Parse(phaseType, "TransformClip");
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
                var battle = Resources.Load<StyleSheet>("ffxu-battle");
                if (battle != null) Root.styleSheets.Add(battle);

                var font = Resources.Load<Font>("Lato-Regular");
                if (font != null)
                {
                    _font = FontAsset.CreateFontAsset(font);
                    if (_font != null)
                    {
                        if (cjkFallbacks) AddCjkFallbacks();
                        Root.style.unityFontDefinition = new StyleFontDefinition(FontDefinition.FromSDFFont(_font));
                    }
                }
            }

            /// <summary>Every family of <c>Ui.LoadCjkFonts</c>'s list that this machine has, in its order.</summary>
            private void AddCjkFallbacks()
            {
                string[] families = { "Noto Sans CJK JP", "Yu Gothic", "Meiryo", "Noto Sans CJK KR", "Malgun Gothic", "Noto Sans CJK SC", "Microsoft YaHei" };
                var installed = new HashSet<string>(Font.GetOSInstalledFontNames(), StringComparer.OrdinalIgnoreCase);
                foreach (string family in families)
                {
                    if (!installed.Contains(family)) continue;
                    var fallback = FontAsset.CreateFontAsset(family, "Regular", 60, 6, GlyphRenderMode.SDFAA);
                    if (fallback != null) _fallbacks.Add(fallback);
                }
                if (_fallbacks.Count > 0) _font!.fallbackFontAssetTable = _fallbacks;
            }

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

                for (int pass = 0; pass < 4; pass++)
                {
                    _updatePhase.Invoke(_updater, new[] { _phaseStyles });
                    _updatePhase.Invoke(_updater, new[] { _phaseLayout });
                    _updatePhase.Invoke(_updater, new[] { _phaseTransform });
                    if (_dispatcher != null && _processEvents != null)
                        _processEvents.Invoke(_dispatcher, null);
                }
            }

            public void Dispose()
            {
                if (_panel is IDisposable d) d.Dispose();
                TextCoreTestFonts.Destroy(_fallbacks);
                TextCoreTestFonts.Destroy(_font);
                if (_owner != null) UnityEngine.Object.DestroyImmediate(_owner);
            }
        }

        private static Label? FindNameLabel(VisualElement row)
        {
            for (int i = 0; i < row.childCount; i++)
            {
                if (row[i] is Label l && !l.ClassListContains("ui-cursor") && !l.ClassListContains("ui-count") && !l.ClassListContains("ui-gear-mark"))
                    return l;
            }
            return null;
        }

        [Test]
        public void TwoColumnBattleItemListNeverCutsCountAndFitsLongNamesBeforeEllipsis()
        {
            using var host = new LayoutHost();
            var go = new GameObject("battle-list-fit-test");
            go.SetActive(false);
            var ui = go.AddComponent<Ui>();
            BattleMenuView? menu = null;
            FfxGame? game = null;
            var view = BattleData.Shared.View;
            try
            {
                menu = new BattleMenuView(host.Root, ui);
                game = new FfxGame(false);
                var text = new UiText();
                text.Bind(game, 1);

                // Reproduce the Calm Lands Arena item grid (owner report 0012):
                // 2-column battle grid with icons, long item names ("Chocobo Feather") and counts ("12", "99").
                menu.Panel.AddToClassList("battle-grid");
                menu.Panel.style.width = 600;
                menu.Panel.style.display = DisplayStyle.Flex;
                menu.Commands.SetColumns(2);
                var names = new[]
                {
                    "Candle of Life",
                    "Petrify Grenade",
                    "Farplane Shadow",
                    "Farplane Wind",
                    "Chocobo Feather",
                    "Lunar Curtain",
                    "Four-Slot Celestial Weapon",
                    "Three Stars",
                };
                var counts = new[] { "12", "7", "6", "60", "99", "5", "99", "24" };
                var icons = new[] { 1, 1, 1, 1, 2, 2, 2, 2 };
                // Select row 4 ("Chocobo Feather", count "99") — the exact row where both name and count ellipsized.
                menu.Commands.Present(names, cursor: 4, scope: 1, enabled: null, local: null, counts: counts, greyed: null, icons: icons, gearMarks: null);

                var cases = new[]
                {
                    (1920, 1080, 0.85f),
                    (1920, 1080, 1.00f),
                    (1920, 1080, 1.50f),
                    (1440, 1080, 0.85f),
                    (1440, 1080, 1.00f),
                    (1440, 1080, 1.50f),
                };

                foreach (var (w, h, scale) in cases)
                {
                    host.LayoutAt(w, h, scale);

                    for (int i = 0; i < names.Length; i++)
                    {
                        var row = menu.Commands.RowElement(i);
                        Assert.That(row, Is.Not.Null, $"row {i} missing at {w}x{h} scale {scale}");

                        var countLabel = row!.Q<Label>(className: "ui-count");
                        Assert.That(countLabel, Is.Not.Null, $"row {i} ({names[i]}) missing .ui-count at {w}x{h} scale {scale}");
                        Assert.That(countLabel!.resolvedStyle.flexShrink, Is.EqualTo(0f),
                            $"row {i} ({names[i]}) count must never shrink (flexShrink={countLabel.resolvedStyle.flexShrink}) at {w}x{h} scale {scale}");
                        Assert.That(countLabel.resolvedStyle.textOverflow, Is.EqualTo(TextOverflow.Clip),
                            $"row {i} ({names[i]}) count must never ellipsize at {w}x{h} scale {scale}");

                        Vector2 countNeed = countLabel.MeasureTextSize(counts[i], 0f, VisualElement.MeasureMode.Undefined, 0f, VisualElement.MeasureMode.Undefined);
                        Assert.That(countLabel.contentRect.width, Is.GreaterThanOrEqualTo(countNeed.x - 1f),
                            $"row {i} ({names[i]}) count '{counts[i]}' clipped: contentWidth={countLabel.contentRect.width:F1} < needed={countNeed.x:F1} at {w}x{h} scale {scale}");

                        var nameLabel = FindNameLabel(row);
                        Assert.That(nameLabel, Is.Not.Null, $"row {i} missing name label");
                        Assert.That(nameLabel!.ClassListContains("ui-copy"), Is.True,
                            $"row {i} name label must retain .ui-copy alongside .ui-row-label so other MenuList stylesheets (e.g. battle results) keep matching");
                        Assert.That(nameLabel.contentRect.width, Is.GreaterThan(10f), $"row {i} name label collapsed");

                        if (nameLabel.resolvedStyle.whiteSpace == WhiteSpace.Normal)
                        {
                            // Wrapped to 2 compact lines: ensure all text fits inside 2 lines without clipping vertically.
                            Vector2 wrapped = nameLabel.MeasureTextSize(names[i], nameLabel.contentRect.width, VisualElement.MeasureMode.Exactly, 0f, VisualElement.MeasureMode.Undefined);
                            Assert.That(wrapped.y, Is.LessThanOrEqualTo(row.contentRect.height + 2f),
                                $"row {i} ('{names[i]}') 2-line wrapped height {wrapped.y:F1} overflows row height {row.contentRect.height:F1} at {w}x{h} scale {scale}");
                        }
                        else
                        {
                            // Single line: must fit without triggering ellipsis.
                            Vector2 single = nameLabel.MeasureTextSize(names[i], 0f, VisualElement.MeasureMode.Undefined, 0f, VisualElement.MeasureMode.Undefined);
                            Assert.That(single.x, Is.LessThanOrEqualTo(nameLabel.contentRect.width + 1.5f),
                                $"row {i} ('{names[i]}') overflows single line ({single.x:F1} > {nameLabel.contentRect.width:F1}) and truncates with ellipsis at {w}x{h} scale {scale}");
                        }
                    }
                }
            }
            finally
            {
                menu?.Dispose();
                game?.Dispose();
                view.BattlerCount = 0;
                view.BattleActive = false;
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void SteadyBattleListWithFitLongLabelsAllocatesZero()
        {
            using var host = new LayoutHost();
            var go = new GameObject("battle-list-steady-alloc-test");
            go.SetActive(false);
            var ui = go.AddComponent<Ui>();
            BattleMenuView? menu = null;
            try
            {
                menu = new BattleMenuView(host.Root, ui);
                menu.Panel.AddToClassList("battle-grid");
                menu.Panel.style.width = 600;
                menu.Panel.style.display = DisplayStyle.Flex;
                menu.Commands.SetColumns(2);
                var names = new[] { "Chocobo Feather", "Petrify Grenade", "Farplane Shadow", "Four-Slot Celestial Weapon" };
                var counts = new[] { "99", "7", "6", "99" };
                var icons = new[] { 1, 1, 2, 2 };

                menu.Commands.Present(names, cursor: 0, scope: 1, enabled: null, local: null, counts: counts, greyed: null, icons: icons, gearMarks: null);
                host.LayoutAt(1920, 1080, 1.0f);
                menu.Commands.Present(names, cursor: 0, scope: 1, enabled: null, local: null, counts: counts, greyed: null, icons: icons, gearMarks: null);

                Allocations.None("steady 2-column battle list with FitLongLabels", () =>
                    menu.Commands.Present(names, cursor: 0, scope: 1, enabled: null, local: null, counts: counts, greyed: null, icons: icons, gearMarks: null));
            }
            finally
            {
                menu?.Dispose();
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void BattleListRowFitStepsThroughShrinkTiersAndTwoLineWrapBeforeTruncation()
        {
            Assert.That(BattleListRowFit.ChooseTier(200f, 150f, 22f, 12), Is.EqualTo(LabelFitTier.Normal));
            Assert.That(BattleListRowFit.ChooseTier(170f, 178f, 22f, 15), Is.EqualTo(LabelFitTier.Tight));
            Assert.That(BattleListRowFit.ChooseTier(150f, 180f, 22f, 15), Is.EqualTo(LabelFitTier.Compact));
            Assert.That(BattleListRowFit.ChooseTier(132f, 180f, 22f, 15), Is.EqualTo(LabelFitTier.Small));
            Assert.That(BattleListRowFit.ChooseTier(110f, 220f, 22f, 20), Is.EqualTo(LabelFitTier.TwoLine));
        }
    }
}
