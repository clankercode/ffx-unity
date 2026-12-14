// FFXU (lane B348, sphere-grid-labels): real UI Toolkit Yoga layout tests for Sphere Grid boxes:
// 1. Passive floating cursor card next to the current character is removed (pointer hover and footer stay).
// 2. No word or name in any Sphere Grid box splits across lines (footer, hover tooltip, inspector).
// 3. Boxes grow rightwards to fit their text up to the screen-edge cap; past the cap, wrap only between whole names.
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using FFXU.Api;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.SphereGrid;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TextCore.LowLevel;
using UnityEngine.TextCore.Text;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    public sealed class SphereGridLabelLayoutTests
    {
        private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        private static readonly string[] EnglishSeven =
        {
            "Tidus", "Yuna", "Auron", "Kimahri", "Wakka", "Lulu", "Rikku",
        };

        private static readonly string[] LongSeven =
        {
            "Alexander", "Bartholomew", "Christopher", "Demetrius", "Evangeline", "Ferdinand", "Guinevere",
        };

        private static readonly string[] JapaneseSeven =
        {
            "ティーダ", "ユウナ", "アーロン", "キマリ", "ワッカ", "ルールー", "リュック",
        };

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
            private readonly List<FontAsset> _fallbacks = new List<FontAsset>();

            internal readonly VisualElement Root;
            internal float LogicalWidth { get; private set; }
            internal float LogicalHeight { get; private set; }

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

                var font = Resources.Load<Font>("Lato-Regular");
                if (font != null)
                {
                    _font = FontAsset.CreateFontAsset(font);
                    if (_font != null)
                    {
                        string[] families = { "Noto Sans CJK JP", "Yu Gothic", "Meiryo", "Noto Sans CJK SC" };
                        foreach (string fam in families)
                        {
                            try
                            {
                                var fb = FontAsset.CreateFontAsset(fam, "Regular", 60, 6, GlyphRenderMode.SDFAA);
                                if (fb != null) _fallbacks.Add(fb);
                            }
                            catch
                            {
                                // System font absent on host; ignore.
                            }
                        }
                        if (_fallbacks.Count > 0) _font.fallbackFontAssetTable = _fallbacks;
                        Root.style.unityFontDefinition = new StyleFontDefinition(FontDefinition.FromSDFFont(_font));
                    }
                }
            }

            internal void LayoutAt(int screenWidth, int screenHeight, float uiScale, SphereGridView? view = null)
            {
                var reference = SafeArea.Reference(screenWidth, screenHeight);
                float k = Mathf.Min(screenWidth / (float)reference.x, screenHeight / (float)reference.y);
                float panelScale = InterfaceScale.Panel(uiScale, screenWidth, screenHeight);
                float pixelsPerUnit = k * panelScale;
                LogicalWidth = screenWidth / pixelsPerUnit;
                LogicalHeight = screenHeight / pixelsPerUnit;

                if (_scaleProp != null && _scaleProp.CanWrite) _scaleProp.SetValue(_panel, panelScale);
                if (_pixelsPerPointProp != null && _pixelsPerPointProp.CanWrite) _pixelsPerPointProp.SetValue(_panel, k);

                Root.style.width = LogicalWidth;
                Root.style.height = LogicalHeight;

                for (int pass = 0; pass < 3; pass++)
                {
                    _updatePhase.Invoke(_updater, new[] { _phaseStyles });
                    _updatePhase.Invoke(_updater, new[] { _phaseLayout });
                    _updatePhase.Invoke(_updater, new[] { _phaseTransform });
                    if (_dispatcher != null && _processEvents != null)
                        _processEvents.Invoke(_dispatcher, null);
                    if (view != null && pass == 0)
                    {
                        var syncFooter = typeof(SphereGridView).GetMethod("SyncFooterMaxWidth", Any);
                        syncFooter?.Invoke(view, new object[] { LogicalWidth });
                    }
                }
            }

            public void Dispose()
            {
                if (_panel is IDisposable d) d.Dispose();
                for (int i = 0; i < _fallbacks.Count; i++)
                    if (_fallbacks[i] != null) UnityEngine.Object.DestroyImmediate(_fallbacks[i]);
                if (_font != null) UnityEngine.Object.DestroyImmediate(_font);
                if (_owner != null) UnityEngine.Object.DestroyImmediate(_owner);
            }
        }

        private static SphereGridBoard BuildTestBoard(SphereGridView view, byte actMask)
        {
            var board = (SphereGridBoard)typeof(SphereGridView).GetField("_board", Any)!.GetValue(view)!;
            board.ResetSynthetic(gridKind: 0, joinedMask: 0x7f);
            board.SetKind(0, bits: 0x0000, amount: 0, glyph: 0x01); // Empty
            board.SetKind(1, bits: 0x0102, amount: 3, glyph: 0x04); // Defense +3
            board.SetKind(2, bits: 0x0107, amount: 3, glyph: 0x09); // Accuracy +3
            board.AddNode(0, 0, kind: 1, actMask: actMask);
            board.AddNode(40, 0, kind: 2, actMask: actMask);
            board.AddLink(0, 1);
            board.RebuildAdjacencyIfNeeded();
            board.CursorNode = 0;
            board.CurrentChr = 3;
            for (int c = 0; c < SphereGridBoard.MaxCharacters; c++)
                board.SetCharacter(c, 0, 5);
            return board;
        }

        private static UiText BuildUiText(string lang, string node0Name, string node1Name)
        {
            var text = new UiText();
            var names = (Dictionary<int, string>)typeof(UiText).GetField("_grid", Any)!.GetValue(text)!;
            names[1] = node0Name;
            names[2] = node1Name;
            typeof(UiText).GetProperty("Language", Any)!.SetValue(text, lang);
            return text;
        }

        private static void SetChrNames(SphereGridView view, string[] names)
        {
            var chrNames = (string[])typeof(SphereGridView).GetField("_chrNames", Any)!.GetValue(view)!;
            for (int c = 0; c < SphereGridBoard.MaxCharacters && c < names.Length; c++)
                chrNames[c] = names[c];
        }

        private static List<VisualElement> VisibleChips(VisualElement root, string prefix)
        {
            var result = new List<VisualElement>();
            for (int c = 0; c < SphereGridBoard.MaxCharacters; c++)
            {
                var chip = root.Q<VisualElement>($"{prefix}{c}");
                if (chip != null && chip.resolvedStyle.display != DisplayStyle.None)
                    result.Add(chip);
            }
            return result;
        }

        private static void AssertChipsIntactAndContained(VisualElement box, VisualElement wrap, List<VisualElement> chips, string ctx)
        {
            Rect boxR = box.worldBound;
            Rect wrapR = wrap.worldBound;
            Assert.That(boxR.width, Is.GreaterThan(20f), $"{ctx}: box not laid out ({boxR})");
            Assert.That(chips.Count, Is.GreaterThanOrEqualTo(1), $"{ctx}: expected visible chips");

            foreach (var chip in chips)
            {
                Rect cr = chip.worldBound;
                var lbl = chip.Q<Label>();
                Assert.That(lbl, Is.Not.Null, $"{ctx}: chip missing label");
                Rect lr = lbl!.worldBound;
                // A single-line 11px chip label must never wrap into 2 lines (~14-18px single line vs >=26px wrapped).
                Assert.That(lr.height, Is.LessThan(24f),
                    $"{ctx}: chip '{lbl.text}' wrapped mid-name (label={lr}, chip={cr}, box={boxR})");
                Assert.That(cr.height, Is.LessThan(28f),
                    $"{ctx}: chip '{lbl.text}' height inflated (chip={cr}, box={boxR})");
                // Chip must stay strictly inside its wrap container and its outer box (no vertical/horizontal overflow).
                Assert.That(cr.yMin, Is.GreaterThanOrEqualTo(wrapR.yMin - 1.5f),
                    $"{ctx}: chip '{lbl.text}' overflowed top of wrap (chip={cr}, wrap={wrapR})");
                Assert.That(cr.yMax, Is.LessThanOrEqualTo(wrapR.yMax + 1.5f),
                    $"{ctx}: chip '{lbl.text}' overflowed bottom of wrap (chip={cr}, wrap={wrapR})");
                Assert.That(cr.yMax, Is.LessThanOrEqualTo(boxR.yMax + 1.0f),
                    $"{ctx}: chip '{lbl.text}' overflowed bottom of outer box (chip={cr}, box={boxR})");
                Assert.That(cr.xMax, Is.LessThanOrEqualTo(boxR.xMax + 1.0f),
                    $"{ctx}: chip '{lbl.text}' overflowed right of outer box (chip={cr}, box={boxR})");
            }
        }

        private static void AssertAllChipsOnSingleLine(List<VisualElement> chips, string ctx)
        {
            Assert.That(chips.Count, Is.GreaterThanOrEqualTo(2), $"{ctx}: need >= 2 chips");
            Rect first = chips[0].worldBound;
            Rect prev = first;
            for (int i = 1; i < chips.Count; i++)
            {
                Rect r = chips[i].worldBound;
                Assert.That(Mathf.Abs(r.yMin - first.yMin), Is.LessThan(3f),
                    $"{ctx}: chip[{i}] split onto another line (first={first}, chip={r})");
                Assert.That(r.xMin, Is.GreaterThanOrEqualTo(prev.xMax - 1.5f),
                    $"{ctx}: chip[{i}] wrapped behind previous chip (prev={prev}, chip={r})");
                prev = r;
            }
        }

        [Test]
        public void PassiveFloatingCursorCardIsRemovedWhilePointerHoverStays()
        {
            var root = new VisualElement();
            using var view = new SphereGridView(root);
            var type = typeof(SphereGridView);
            var board = BuildTestBoard(view, actMask: 0x58); // Kimahri + Wakka + Rikku
            var text = BuildUiText("en", "Defense +3", "Accuracy +3");

            var updateHover = type.GetMethod("UpdateHoverTooltip", Any)!;
            var hoverBox = root.Q<VisualElement>("sphere-hover")!;
            var hoverTitle = root.Q<Label>("sphere-hover-title")!;

            // With no pointer hover, the passive floating box next to the character/cursor must stay hidden at every zoom.
            type.GetField("_pointerInside", Any)!.SetValue(view, false);
            type.GetField("_hoveredNode", Any)!.SetValue(view, -1);
            board.CursorNode = 0;

            foreach (float scale in new[] { 2.40f, 1.25f, 0.62f, 0.26f })
            {
                type.GetField("_scale", Any)!.SetValue(view, scale);
                updateHover.Invoke(view, new object[] { text, 6 });
                Assert.That(hoverBox.style.display.value, Is.EqualTo(DisplayStyle.None),
                    $"passive floating cursor box must be hidden at scale {scale} when pointer is not hovering a node");
            }

            // Explicit pointer hover on ANY node (including the current character's cursor node) must still show the hover box.
            type.GetField("_pointerInside", Any)!.SetValue(view, true);
            type.GetField("_hoveredNode", Any)!.SetValue(view, 0);
            type.GetField("_scale", Any)!.SetValue(view, 1.25f);
            updateHover.Invoke(view, new object[] { text, 6 });
            Assert.That(hoverBox.style.display.value, Is.Not.EqualTo(DisplayStyle.None),
                "pointer hover over current character's node must still show hover box");
            Assert.That(hoverTitle.text, Is.EqualTo("Defense +3"));

            // Leaving pointer hover hides it immediately.
            type.GetField("_pointerInside", Any)!.SetValue(view, false);
            type.GetField("_hoveredNode", Any)!.SetValue(view, -1);
            updateHover.Invoke(view, new object[] { text, 6 });
            Assert.That(hoverBox.style.display.value, Is.EqualTo(DisplayStyle.None));
        }

        [Test]
        public void FooterUnlockedRowStaysOnSingleLineWhenRoomExistsAndNeverOverlaps()
        {
            using var host = new LayoutHost();
            using var view = new SphereGridView(host.Root);
            var type = typeof(SphereGridView);
            var sgRoot = host.Root.Q<VisualElement>("sphere-grid")!;
            Ui.Show(sgRoot, true);

            var renderFooter = type.GetMethod("RenderFooter", Any)!;
            var footer = host.Root.Q<VisualElement>("sphere-title")!;
            var footerWrap = host.Root.Q<VisualElement>("sphere-footer-unlocked")!;
            var footerHelp = footer.Q<Label>(className: "sg-footer-help")!;
            var footerHints = footer.Q<Label>(className: "sg-footer-hints")!;
            var toolbar = host.Root.Q<VisualElement>("sphere-toolbar")!;
            var snap = new Snapshot();

            // Exact owner bug 2214 & 2218 cases (2625x1347 @ 100% -> panel 0.80) plus 1920x1080 and 1280x720.
            var cases = new (string Label, int W, int H, byte Mask, int ActiveChr, string[] Names, string Lang, string NodeName, string Help)[]
            {
                ("2214-Yuna-Rikku-2625", 2625, 1347, (1 << 1) | (1 << 6), 1, EnglishSeven, "en", "Accuracy +3", "Raises Accuracy by 3 points."),
                ("2218-Kimahri-Wakka-2625", 2625, 1347, (1 << 3) | (1 << 4), 3, EnglishSeven, "en", "Defense +3", "Raises Defense by 3 points."),
                ("7-english-2625", 2625, 1347, 0x7f, 3, EnglishSeven, "en", "Defense +3", "Raises Defense by 3 points."),
                ("7-english-1920", 1920, 1080, 0x7f, 0, EnglishSeven, "en", "Magic Defense +4", "Raises Magic Defense by 4 points."),
                ("7-english-1280", 1280, 720, 0x7f, 6, EnglishSeven, "en", "Strength +4", "Raises Strength by 4 points."),
                ("7-long-2625", 2625, 1347, 0x7f, 2, LongSeven, "en", "Magic Defense +4", "Raises Magic Defense by 4 points."),
                ("7-jp-1920", 1920, 1080, 0x7f, 1, JapaneseSeven, "jp", "物理防御＋４", "物理防御が４ポイントアップします。"),
            };

            foreach (var tc in cases)
            {
                BuildTestBoard(view, tc.Mask);
                SetChrNames(view, tc.Names);
                var text = BuildUiText(tc.Lang, tc.NodeName, tc.NodeName);
                type.GetField("_footerCursor", Any)!.SetValue(view, int.MinValue);
                renderFooter.Invoke(view, new object[] { snap, text, tc.ActiveChr, 0, false });
                Ui.Text(footerHelp, tc.Help);
                Ui.Show(footerHelp, true);

                host.LayoutAt(tc.W, tc.H, 1.0f, view);

                var chips = VisibleChips(host.Root, "sphere-footer-unlock-");
                AssertChipsIntactAndContained(footer, footerWrap, chips, tc.Label);
                AssertAllChipsOnSingleLine(chips, tc.Label);

                // Unlocked row must not vertically overlap the help text above or hints below.
                Assert.That(footerWrap.worldBound.yMin, Is.GreaterThanOrEqualTo(footerHelp.worldBound.yMax - 1f),
                    $"{tc.Label}: unlocked row overlapped help text above (help={footerHelp.worldBound}, wrap={footerWrap.worldBound})");
                Assert.That(footerHints.worldBound.yMin, Is.GreaterThanOrEqualTo(footerWrap.worldBound.yMax - 1f),
                    $"{tc.Label}: unlocked row overlapped hints text below (wrap={footerWrap.worldBound}, hints={footerHints.worldBound})");
                Assert.That(footer.worldBound.xMax, Is.LessThanOrEqualTo(toolbar.worldBound.xMin - 8f),
                    $"{tc.Label}: footer collided with bottom-right toolbar (footer={footer.worldBound}, toolbar={toolbar.worldBound})");
            }
        }

        [Test]
        public void FooterExpandsRightwardsForLongListsAndWrapsBetweenWholeNamesPastCap()
        {
            using var host = new LayoutHost();
            using var view = new SphereGridView(host.Root);
            var type = typeof(SphereGridView);
            var sgRoot = host.Root.Q<VisualElement>("sphere-grid")!;
            Ui.Show(sgRoot, true);

            var renderFooter = type.GetMethod("RenderFooter", Any)!;
            var footer = host.Root.Q<VisualElement>("sphere-title")!;
            var footerWrap = host.Root.Q<VisualElement>("sphere-footer-unlocked")!;
            var footerHints = footer.Q<Label>(className: "sg-footer-hints")!;
            var toolbar = host.Root.Q<VisualElement>("sphere-toolbar")!;
            var snap = new Snapshot();

            // 1. Measure box width with 1 name vs 7 long names on 1920x1080: box must grow rightwards.
            BuildTestBoard(view, 0x01);
            SetChrNames(view, LongSeven);
            var text = BuildUiText("en", "Defense +3", "Accuracy +3");
            type.GetField("_footerCursor", Any)!.SetValue(view, int.MinValue);
            renderFooter.Invoke(view, new object[] { snap, text, 0, 0, false });
            host.LayoutAt(1920, 1080, 1.0f, view);
            float widthOne = footer.worldBound.width;

            BuildTestBoard(view, 0x7f);
            type.GetField("_footerCursor", Any)!.SetValue(view, int.MinValue);
            renderFooter.Invoke(view, new object[] { snap, text, 0, 0, false });
            host.LayoutAt(1920, 1080, 1.0f, view);
            float widthSeven = footer.worldBound.width;

            Assert.That(widthSeven, Is.GreaterThan(widthOne + 80f),
                $"footer box must expand rightwards for 7 long names (1-name={widthOne:F1}, 7-name={widthSeven:F1})");
            var chipsWide = VisibleChips(host.Root, "sphere-footer-unlock-");
            AssertChipsIntactAndContained(footer, footerWrap, chipsWide, "wide-7-long");
            AssertAllChipsOnSingleLine(chipsWide, "wide-7-long");

            // 2. Narrow viewport (1024x768 @ 150% scale -> logical ~682px): 7 long names exceed cap and wrap cleanly between whole chips.
            host.LayoutAt(1024, 768, 1.5f, view);
            var chipsNarrow = VisibleChips(host.Root, "sphere-footer-unlock-");
            AssertChipsIntactAndContained(footer, footerWrap, chipsNarrow, "narrow-7-long");
            Assert.That(footer.worldBound.xMax, Is.LessThanOrEqualTo(host.LogicalWidth - 10f),
                $"narrow footer must stay within screen edge (footer={footer.worldBound}, logicalW={host.LogicalWidth})");
            Assert.That(footer.worldBound.xMax, Is.LessThanOrEqualTo(toolbar.worldBound.xMin + 2f),
                $"narrow footer must stay clear of toolbar (footer={footer.worldBound}, toolbar={toolbar.worldBound})");
            Assert.That(footerHints.worldBound.yMin, Is.GreaterThanOrEqualTo(footerWrap.worldBound.yMax - 1f),
                "narrow wrapped unlocked row must push hints down without overlapping");
        }

        [Test]
        public void HoverTooltipExpandsRightwardsForSevenNamesAndJpTextWithoutSplitting()
        {
            using var host = new LayoutHost();
            using var view = new SphereGridView(host.Root);
            var type = typeof(SphereGridView);
            var sgRoot = host.Root.Q<VisualElement>("sphere-grid")!;
            Ui.Show(sgRoot, true);

            var updateHover = type.GetMethod("UpdateHoverTooltip", Any)!;
            var hoverBox = host.Root.Q<VisualElement>("sphere-hover")!;
            var hoverTitle = host.Root.Q<Label>("sphere-hover-title")!;
            var hoverSub = host.Root.Q<Label>("sphere-hover-sub")!;
            var hoverWrap = host.Root.Q<VisualElement>("sphere-hover-unlocked")!;

            type.GetField("_pointerInside", Any)!.SetValue(view, true);
            type.GetField("_hoveredNode", Any)!.SetValue(view, 0);
            type.GetField("_lastPointerPos", Any)!.SetValue(view, new Vector2(200f, 300f));

            var wideCases = new (string Label, int W, int H, byte Mask, int ActiveChr, string[] Names, string Lang, string NodeName)[]
            {
                ("hover-2-kimahri-wakka-2625", 2625, 1347, (1 << 3) | (1 << 4), 3, EnglishSeven, "en", "Defense +3"),
                ("hover-7-english-1920", 1920, 1080, 0x7f, 0, EnglishSeven, "en", "Magic Defense +4"),
                ("hover-7-long-2625", 2625, 1347, 0x7f, 2, LongSeven, "en", "Magic Defense +4"),
                ("hover-7-jp-1920", 1920, 1080, 0x7f, 6, JapaneseSeven, "jp", "オートプロテス"),
            };

            foreach (var tc in wideCases)
            {
                BuildTestBoard(view, tc.Mask);
                SetChrNames(view, tc.Names);
                var text = BuildUiText(tc.Lang, tc.NodeName, tc.NodeName);
                type.GetField("_hoverKey", Any)!.SetValue(view, null);
                updateHover.Invoke(view, new object[] { text, tc.ActiveChr });
                host.LayoutAt(tc.W, tc.H, 1.0f, view);
                // Run once more so positioning/maxWidth sees laid-out canvas width.
                updateHover.Invoke(view, new object[] { text, tc.ActiveChr });
                host.LayoutAt(tc.W, tc.H, 1.0f, view);

                Assert.That(hoverBox.resolvedStyle.display, Is.Not.EqualTo(DisplayStyle.None), tc.Label);
                Assert.That(hoverTitle.worldBound.height, Is.LessThan(28f),
                    $"{tc.Label}: hover title wrapped ({hoverTitle.worldBound})");
                Assert.That(hoverSub.worldBound.height, Is.LessThan(24f),
                    $"{tc.Label}: hover subtitle wrapped ({hoverSub.worldBound})");

                var chips = VisibleChips(host.Root, "sphere-hover-unlock-");
                AssertChipsIntactAndContained(hoverBox, hoverWrap, chips, tc.Label);
                AssertAllChipsOnSingleLine(chips, tc.Label);
                Assert.That(hoverBox.worldBound.xMax, Is.LessThanOrEqualTo(host.LogicalWidth - 4f),
                    $"{tc.Label}: hover box overflowed right screen edge ({hoverBox.worldBound}, logicalW={host.LogicalWidth})");
            }

            // Narrow viewport with 7 long names: capped at screen edge, wraps only between whole chips, stays inside box.
            BuildTestBoard(view, 0x7f);
            SetChrNames(view, LongSeven);
            var longText = BuildUiText("en", "Magic Defense +4", "Accuracy +3");
            type.GetField("_hoverKey", Any)!.SetValue(view, null);
            updateHover.Invoke(view, new object[] { longText, 0 });
            host.LayoutAt(1024, 768, 1.5f, view);
            updateHover.Invoke(view, new object[] { longText, 0 });
            host.LayoutAt(1024, 768, 1.5f, view);

            var narrowChips = VisibleChips(host.Root, "sphere-hover-unlock-");
            AssertChipsIntactAndContained(hoverBox, hoverWrap, narrowChips, "hover-narrow-7-long");
            Assert.That(hoverBox.worldBound.xMax, Is.LessThanOrEqualTo(host.LogicalWidth - 4f),
                $"narrow hover box must stay inside screen edge (box={hoverBox.worldBound}, logicalW={host.LogicalWidth})");
        }

        [Test]
        public void InspectorOwnerListNeverSplitsNamesMidNameAndGrowsRightwards()
        {
            using var host = new LayoutHost();
            using var view = new SphereGridView(host.Root);
            var type = typeof(SphereGridView);
            var sgRoot = host.Root.Q<VisualElement>("sphere-grid")!;
            Ui.Show(sgRoot, true);

            BuildTestBoard(view, 0x7f);
            SetChrNames(view, JapaneseSeven);
            var text = BuildUiText("jp", "物理防御＋４", "命中＋３");
            type.GetField("_lastText", Any)!.SetValue(view, text);
            type.GetField("_open", Any)!.SetValue(view, true);

            view.InspectNodeForTest(0);
            host.LayoutAt(1920, 1080, 1.0f, view);

            var inspector = host.Root.Q<VisualElement>("sphere-inspector")!;
            Assert.That(inspector.resolvedStyle.display, Is.Not.EqualTo(DisplayStyle.None));

            // Inspector must present unlocked character names as whole non-splitting chips (never plain text that splits JP names mid-word).
            var inspWrap = host.Root.Q<VisualElement>("sphere-insp-unlocked");
            Assert.That(inspWrap, Is.Not.Null, "inspector should render unlocked character names as whole non-splitting chips");
            var chips = VisibleChips(host.Root, "sphere-insp-unlock-");
            Assert.That(chips.Count, Is.EqualTo(7), "all 7 unlocked characters should appear as intact chips in inspector");
            AssertChipsIntactAndContained(inspector, inspWrap!, chips, "inspector-7-jp");
            AssertAllChipsOnSingleLine(chips, "inspector-7-jp");
            Assert.That(inspector.worldBound.xMax, Is.LessThanOrEqualTo(host.LogicalWidth - 18f));
        }

        [Test]
        public void InspectorActionButtonsNeverFalseWrapOrClipAtFractionalPanelScale()
        {
            using var host = new LayoutHost();
            using var view = new SphereGridView(host.Root);
            var type = typeof(SphereGridView);
            var sgRoot = host.Root.Q<VisualElement>("sphere-grid")!;
            Ui.Show(sgRoot, true);

            var board = (SphereGridBoard)type.GetField("_board", Any)!.GetValue(view)!;
            board.ResetSynthetic(gridKind: 0, joinedMask: 0x7f);
            board.SetKind(1, bits: 0x0102, amount: 3, glyph: 0x04);
            board.AddNode(0, 0, kind: 1, actMask: 0x01);
            board.AddNode(40, 0, kind: 1, actMask: 0x00);
            board.AddLink(0, 1);
            board.AddSphere(0x2046, sphereId: 0, count: 10, behaviour: 1, activates: 0x0103, range: 1, special: 0);
            board.RebuildAdjacencyIfNeeded();
            board.CursorNode = 0;
            board.CurrentChr = 0;
            board.SetCharacter(0, 0, 10);

            var text = BuildUiText("en", "Defense +3", "Defense +3");
            var kernel = (Dictionary<int, string>)typeof(UiText).GetField("_kernel", Any)!.GetValue(text)!;
            kernel[0x2046] = "Power Sphere";
            type.GetField("_lastText", Any)!.SetValue(view, text);
            type.GetField("_open", Any)!.SetValue(view, true);

            view.InspectNodeForTest(1);

            var inspector = host.Root.Q<VisualElement>("sphere-inspector")!;
            var actions = inspector.Q<VisualElement>(className: "sg-insp-actions")!;
            var btnMove = (Button)type.GetField("_btnMove", Any)!.GetValue(view)!;
            var btnSweep = (Button)type.GetField("_btnSweep", Any)!.GetValue(view)!;
            var btnActivate = (Button)type.GetField("_btnActivate", Any)!.GetValue(view)!;

            var viewports = new (string Name, int W, int H, float Scale)[]
            {
                ("1280x720@100", 1280, 720, 1.0f),
                ("1920x1080@100", 1920, 1080, 1.0f),
                ("2625x1347@100", 2625, 1347, 1.0f),
                ("2560x1080@100", 2560, 1080, 1.0f),
                ("3440x1440@100", 3440, 1440, 1.0f),
            };

            foreach (var vp in viewports)
            {
                host.LayoutAt(vp.W, vp.H, vp.Scale, view);
                Rect ir = inspector.worldBound;
                Rect ar = actions.worldBound;
                Rect bm = btnMove.worldBound;
                Rect bs = btnSweep.worldBound;
                Rect ba = btnActivate.worldBound;

                Assert.That(bm.yMax, Is.LessThanOrEqualTo(ir.yMax + 1f), $"{vp.Name}: Move button clipped bottom of inspector (insp={ir}, btn={bm})");
                Assert.That(bs.yMax, Is.LessThanOrEqualTo(ir.yMax + 1f), $"{vp.Name}: Sweep button clipped bottom of inspector (insp={ir}, btn={bs})");
                Assert.That(ba.yMax, Is.LessThanOrEqualTo(ir.yMax + 1f), $"{vp.Name}: Activate button clipped bottom of inspector (insp={ir}, btn={ba})");
                Assert.That(ba.yMax, Is.LessThanOrEqualTo(ar.yMax + 1f), $"{vp.Name}: Activate button overflowed actions container (actions={ar}, btn={ba})");
                Assert.That(Mathf.Abs(bs.yMin - bm.yMin), Is.LessThan(3f), $"{vp.Name}: Sweep button falsely wrapped onto a second line (move={bm}, sweep={bs})");
                Assert.That(Mathf.Abs(ba.yMin - bm.yMin), Is.LessThan(3f), $"{vp.Name}: Activate button falsely wrapped onto a second line (move={bm}, act={ba})");
                Assert.That(ba.xMax, Is.LessThanOrEqualTo(ir.xMax + 1f), $"{vp.Name}: Activate button overflowed right of inspector (insp={ir}, btn={ba})");
            }
        }

        [Test]
        public void InspectorRespectsWideRightDockPanelWithoutOverlap()
        {
            using var host = new LayoutHost();
            using var view = new SphereGridView(host.Root);
            var type = typeof(SphereGridView);
            var sgRoot = host.Root.Q<VisualElement>("sphere-grid")!;
            Ui.Show(sgRoot, true);

            var board = (SphereGridBoard)type.GetField("_board", Any)!.GetValue(view)!;
            board.ResetSynthetic(gridKind: 0, joinedMask: 0x7f);
            board.SetKind(1, bits: 0x0102, amount: 3, glyph: 0x04);
            board.SetKind(2, bits: 0x0107, amount: 3, glyph: 0x09);
            board.SetKind(3, bits: 0x0100, amount: 4, glyph: 0x0a);
            board.SetKind(4, bits: 0x0103, amount: 4, glyph: 0x05);
            for (int i = 0; i < 7; i++)
                board.AddNode((short)(i * 40), 0, kind: (ushort)(1 + (i % 4)), actMask: (byte)(i == 0 ? 0x7f : 0));
            for (int i = 0; i < 6; i++)
                board.AddLink((ushort)i, (ushort)(i + 1));
            board.AddSphere(0x2046, sphereId: 0, count: 24, behaviour: 1, activates: 0x0103, range: 1, special: 0);
            board.AddSphere(0x2047, sphereId: 1, count: 55, behaviour: 1, activates: 0x020c, range: 1, special: 0);
            board.AddSphere(0x2048, sphereId: 2, count: 17, behaviour: 1, activates: 0x00d0, range: 1, special: 0);
            board.RebuildAdjacencyIfNeeded();
            board.CursorNode = 0;
            board.CurrentChr = 0;
            for (int c = 0; c < SphereGridBoard.MaxCharacters; c++)
                board.SetCharacter(c, 0, 25);

            SetChrNames(view, LongSeven);
            var text = BuildUiText("en", "Defense +3", "Magic Defense +4");
            var gridNames = (Dictionary<int, string>)typeof(UiText).GetField("_grid", Any)!.GetValue(text)!;
            gridNames[3] = "HP +200";
            gridNames[4] = "Magic +4";
            var kernel = (Dictionary<int, string>)typeof(UiText).GetField("_kernel", Any)!.GetValue(text)!;
            kernel[0x2046] = "Power Sphere";
            kernel[0x2047] = "Mana Sphere";
            kernel[0x2048] = "Speed Sphere";
            type.GetField("_lastText", Any)!.SetValue(view, text);
            type.GetField("_open", Any)!.SetValue(view, true);

            var inspector = host.Root.Q<VisualElement>("sphere-inspector")!;
            var panelBox = host.Root.Q<VisualElement>("sphere-panel")!;
            Ui.Show(panelBox, true);
            panelBox.AddToClassList("sg-panel-wide");
            view.InspectNodeForTest(6);

            foreach (var (name, w, h, scale) in new[]
            {
                ("1280x720@100", 1280, 720, 1.0f),
                ("1280x720@162", 1280, 720, 1.62f),
                ("1920x1080@100", 1920, 1080, 1.0f),
                ("2625x1347@100", 2625, 1347, 1.0f),
                ("2560x1080@100", 2560, 1080, 1.0f),
                ("1024x768@162", 1024, 768, 1.62f),
            })
            {
                host.LayoutAt(w, h, scale, view);
                Rect ir = inspector.worldBound;
                Rect pr = panelBox.worldBound;
                Assert.That(ir.xMax, Is.LessThanOrEqualTo(pr.xMin - 4f),
                    $"{name}: inspector overlapped wide right-dock panel (insp={ir}, panel={pr})");
            }
        }

        [Test]
        public void SweepBannerStopButtonAndToastNeverOverflowDockAtAnyScale()
        {
            using var host = new LayoutHost();
            using var view = new SphereGridView(host.Root);
            var type = typeof(SphereGridView);
            Ui.Show(host.Root.Q<VisualElement>("sphere-grid")!, true);

            var dockArea = host.Root.Q<VisualElement>("sphere-dock-area")!;
            var sweepBanner = (VisualElement)type.GetField("_sweepBanner", Any)!.GetValue(view)!;
            var sweepText = (Label)type.GetField("_sweepText", Any)!.GetValue(view)!;
            var sweepPill = sweepBanner.Q<VisualElement>(className: "sg-sweep-pill")!;
            var sweepStop = sweepBanner.Q<Button>(className: "sg-sweep-stop")!;
            var toastHost = (VisualElement)type.GetField("_toastHost", Any)!.GetValue(view)!;
            var toastText = (Label)type.GetField("_toastText", Any)!.GetValue(view)!;
            var toastCard = toastHost.Q<VisualElement>(className: "sg-toast")!;

            Ui.Show(sweepBanner, true);
            Ui.Show(toastHost, true);

            string[] messages =
            {
                "Sweeping to #521...  ·  Step 22/28  ·  Activating Magic Defense +4",
                "ノード#521へスウィープ移動中...  ·  ステップ 22/28  ·  オートプロテス・魔法防御＋４を発動しています",
                "Sweeping to #521...  ·  Step 22/28  ·  Activating Really Long Ability Name That Exceeds A Narrow Screen Width",
            };

            foreach (string msg in messages)
            {
                Ui.Text(sweepText, msg);
                Ui.Text(toastText, msg);
                foreach (var (name, w, h, scale) in new[]
                {
                    ("1280x720@100", 1280, 720, 1.0f),
                    ("1280x720@162", 1280, 720, 1.62f),
                    ("1920x1080@100", 1920, 1080, 1.0f),
                    ("2625x1347@100", 2625, 1347, 1.0f),
                    ("2560x1080@100", 2560, 1080, 1.0f),
                    ("1024x768@162", 1024, 768, 1.62f),
                })
                {
                    host.LayoutAt(w, h, scale, view);
                    Rect dr = dockArea.worldBound;
                    Rect sp = sweepPill.worldBound;
                    Rect st = sweepStop.worldBound;
                    Rect tc = toastCard.worldBound;

                    Assert.That(sp.xMin, Is.GreaterThanOrEqualTo(dr.xMin - 1f), $"{name}: sweep pill overflowed dock left (dock={dr}, pill={sp})");
                    Assert.That(sp.xMax, Is.LessThanOrEqualTo(dr.xMax + 1f), $"{name}: sweep pill overflowed dock right (dock={dr}, pill={sp})");
                    Assert.That(st.xMax, Is.LessThanOrEqualTo(sp.xMax + 1f), $"{name}: Stop [Esc] button clipped/pushed past sweep pill (pill={sp}, stop={st})");
                    Assert.That(st.xMax, Is.LessThanOrEqualTo(host.LogicalWidth - 1f), $"{name}: Stop [Esc] button pushed off screen (stop={st}, logicalW={host.LogicalWidth})");
                    Assert.That(st.height, Is.LessThan(34f), $"{name}: Stop [Esc] button wrapped ({st})");
                    Assert.That(tc.xMin, Is.GreaterThanOrEqualTo(dr.xMin - 1f), $"{name}: toast overflowed dock left (dock={dr}, toast={tc})");
                    Assert.That(tc.xMax, Is.LessThanOrEqualTo(dr.xMax + 1f), $"{name}: toast overflowed dock right (dock={dr}, toast={tc})");
                }
            }
        }

        [Test]
        public void SettledHoverTriggersZeroLayoutRebuildsAndJpFitsAllViewports()
        {
            using var host = new LayoutHost();
            using var view = new SphereGridView(host.Root);
            var type = typeof(SphereGridView);
            Ui.Show(host.Root.Q<VisualElement>("sphere-grid")!, true);

            BuildTestBoard(view, 0x7f);
            SetChrNames(view, JapaneseSeven);
            var text = BuildUiText("jp", "物理防御＋４（長いノード名）", "命中＋３");
            var renderFooter = type.GetMethod("RenderFooter", Any)!;
            var updateHover = type.GetMethod("UpdateHoverTooltip", Any)!;
            var footer = host.Root.Q<VisualElement>("sphere-title")!;
            var footerWrap = host.Root.Q<VisualElement>("sphere-footer-unlocked")!;
            var toolbar = host.Root.Q<VisualElement>("sphere-toolbar")!;
            var hoverBox = host.Root.Q<VisualElement>("sphere-hover")!;
            var hoverWrap = host.Root.Q<VisualElement>("sphere-hover-unlocked")!;
            var hoverChipsHost = host.Root.Q<VisualElement>("sphere-hover-unlocked-chips")!;
            var snap = new Snapshot();

            foreach (var (name, w, h, scale) in new[]
            {
                ("1280x720@100", 1280, 720, 1.0f),
                ("1920x1080@100", 1920, 1080, 1.0f),
                ("2625x1347@100", 2625, 1347, 1.0f),
                ("2560x1080@100", 2560, 1080, 1.0f),
                ("3440x1440@100", 3440, 1440, 1.0f),
                ("1024x768@162", 1024, 768, 1.62f),
            })
            {
                type.GetField("_footerCursor", Any)!.SetValue(view, int.MinValue);
                renderFooter.Invoke(view, new object[] { snap, text, 0, 0, false });
                type.GetField("_pointerInside", Any)!.SetValue(view, true);
                type.GetField("_hoveredNode", Any)!.SetValue(view, 0);
                type.GetField("_hoverKey", Any)!.SetValue(view, null);
                host.LayoutAt(w, h, scale, view);
                type.GetField("_lastPointerPos", Any)!.SetValue(view, new Vector2(host.LogicalWidth - 24f, host.LogicalHeight - 24f));
                updateHover.Invoke(view, new object[] { text, 0 });
                host.LayoutAt(w, h, scale, view);

                var footerChips = VisibleChips(host.Root, "sphere-footer-unlock-");
                var hoverChips = VisibleChips(host.Root, "sphere-hover-unlock-");
                AssertChipsIntactAndContained(footer, footerWrap, footerChips, $"jp-footer-{name}");
                AssertChipsIntactAndContained(hoverBox, hoverWrap, hoverChips, $"jp-hover-{name}");
                Assert.That(footer.worldBound.xMax, Is.LessThanOrEqualTo(toolbar.worldBound.xMin - 4f),
                    $"jp-footer-{name}: collided with toolbar (footer={footer.worldBound}, toolbar={toolbar.worldBound})");
                Assert.That(hoverBox.worldBound.xMax, Is.LessThanOrEqualTo(host.LogicalWidth - 2f),
                    $"jp-hover-{name}: ran off right edge (hover={hoverBox.worldBound}, logicalW={host.LogicalWidth})");
                Assert.That(hoverBox.worldBound.xMin, Is.GreaterThanOrEqualTo(2f),
                    $"jp-hover-{name}: ran off left edge (hover={hoverBox.worldBound})");
            }

            // Verify zero GeometryChangedEvents across 10 frames of pointer motion over the same hovered node.
            int geomEvents = 0;
            hoverBox.RegisterCallback<GeometryChangedEvent>(_ => geomEvents++);
            hoverChipsHost.RegisterCallback<GeometryChangedEvent>(_ => geomEvents++);
            footer.RegisterCallback<GeometryChangedEvent>(_ => geomEvents++);
            for (int f = 0; f < 10; f++)
            {
                type.GetField("_lastPointerPos", Any)!.SetValue(view, new Vector2(host.LogicalWidth - 30f - f * 2f, 260f + f));
                updateHover.Invoke(view, new object[] { text, 0 });
                host.LayoutAt(1024, 768, 1.62f, view);
            }
            Assert.That(geomEvents, Is.EqualTo(0), "hovering the same node must not trigger per-frame layout rebuilds");
        }

        [Test]
        public void SphereGridStylesForbidMidNameWrappingOnAllNodeAndStatusLabels()
        {
            string uss = File.ReadAllText(Path.Combine(
                Application.dataPath, "FFXU/Runtime/UI/Resources/ffxu-sphere-grid.uss"));

            string[] nowrapSelectors =
            {
                ".sg-chr-tag-name",
                ".sg-node-tag",
                ".sg-region-tag",
                ".sg-stat-name",
                ".sg-stat-value",
                ".sg-hero-name",
                ".sg-slv-pill",
                ".sg-mode-pill",
                ".sg-party-name",
                ".sg-party-slv",
                ".sg-stock-text",
                ".sg-sweep-text",
                ".sg-toast-text",
                ".sg-panel-header",
                ".sg-panel-label",
                ".sg-panel-qty",
                ".sg-insp-title",
                ".sg-hover-title",
                ".sg-hover-unlocked-label",
                ".sg-unlock-name",
                ".sg-footer-node",
            };

            foreach (string sel in nowrapSelectors)
            {
                string escaped = Regex.Escape(sel);
                var m = Regex.Match(uss, @"(?<!\S)" + escaped + @"\s*\{([^}]*)\}");
                Assert.That(m.Success, Is.True, $"missing USS rule for {sel}");
                Assert.That(m.Groups[1].Value, Does.Contain("white-space: nowrap;"),
                    $"{sel} must set white-space: nowrap so labels/names never split across lines");
            }
        }
    }
}
