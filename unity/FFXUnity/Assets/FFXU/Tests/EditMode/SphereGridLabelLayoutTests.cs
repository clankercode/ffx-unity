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

        private static readonly string[] KoreanSeven =
        {
            "티다스", "유나", "아우론", "키마리", "와카", "룰루", "리쿠",
        };

        private static readonly string[] ChineseSeven =
        {
            "提达斯", "尤娜", "奥隆", "基马利", "瓦卡", "露露", "莉可",
        };

        // Lane B540: stand-ins about as long as the longest node text the game uses in each of its eight text
        // languages (the game's own strings live in its text files, which EditMode tests never read): a long node
        // name, seven long character names for the "Unlocked by" chips and a help line of two sentences.
        private static readonly (string Lang, string[] Names, string Node, string Help)[] TallTextByLanguage =
        {
            ("en", LongSeven, "Magic Defense +4",
                "Raises Magic Defense by 4 points. The effect lasts until the battle ends and stacks with Protect."),
            ("fr", LongSeven, "Défense magique +4",
                "Augmente la Défense magique de 4 points. L'effet dure jusqu'à la fin du combat et se cumule avec Blindage."),
            ("de", LongSeven, "Magische Abwehr +4",
                "Erhöht die Magische Abwehr um 4 Punkte. Der Effekt hält bis zum Ende des Kampfes an und summiert sich mit Schutz."),
            ("it", LongSeven, "Difesa magica +4",
                "Aumenta la Difesa magica di 4 punti. L'effetto dura fino alla fine della battaglia e si somma a Protezione."),
            ("es", LongSeven, "Defensa mágica +4",
                "Aumenta la Defensa mágica en 4 puntos. El efecto dura hasta que termina el combate y se suma a Escudo."),
            ("jp", JapaneseSeven, "魔法防御＋４",
                "魔法防御が４ポイントアップします。効果は戦闘が終わるまで続き、防御魔法と重複します。"),
            ("kr", KoreanSeven, "마법방어＋４",
                "마법방어를 4 포인트 올린다. 효과는 전투가 끝날 때까지 지속되고 방어 마법과 중복된다."),
            ("ch", ChineseSeven, "魔法防御＋４",
                "魔法防御提高4点。效果持续到战斗结束，可与防御魔法叠加。"),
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
                TextCoreTestFonts.Destroy(_fallbacks);
                TextCoreTestFonts.Destroy(_font);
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
                ".sg-stock-tooltip-text",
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

        private static void PopulateAllSphereKindsForTest(SphereGridBoard board, UiText text, bool includeSyntheticModSphere, bool includeZeroCounts)
        {
            var kernel = (Dictionary<int, string>)typeof(UiText).GetField("_kernel", Any)!.GetValue(text)!;
            // Basic activators (must stay in row 1, never duplicated in the extra row).
            board.AddSphere(0x2046, sphereId: 0x00, count: 97, behaviour: 1, activates: 0x0103, range: 1, special: 0); kernel[0x2046] = "Power Sphere";
            board.AddSphere(0x2047, sphereId: 0x01, count: 97, behaviour: 1, activates: 0x020c, range: 1, special: 0); kernel[0x2047] = "Mana Sphere";
            board.AddSphere(0x2048, sphereId: 0x02, count: 98, behaviour: 1, activates: 0x00d0, range: 1, special: 0); kernel[0x2048] = "Speed Sphere";
            board.AddSphere(0x2049, sphereId: 0x03, count: 98, behaviour: 1, activates: 0x0400, range: 1, special: 0); kernel[0x2049] = "Ability Sphere";
            board.AddSphere(0x204a, sphereId: 0x04, count: 3, behaviour: 1, activates: 0x0020, range: 1, special: 0); kernel[0x204a] = "Fortune Sphere";

            // Add non-basic spheres in intentionally scrambled order to prove stable grouping/sorting.
            board.AddSphere(0x2063, sphereId: 0x14, count: 2, behaviour: 2, activates: 0, range: 0x20, special: 15); kernel[0x2063] = "Warp Sphere";
            board.AddSphere(0x2060, sphereId: 0x11, count: 5, behaviour: 2, activates: 0, range: 0x20, special: 12); kernel[0x2060] = "Return Sphere";
            board.AddSphere(0x2062, sphereId: 0x13, count: 3, behaviour: 2, activates: 0, range: 0x20, special: 13); kernel[0x2062] = "Teleport Sphere";
            board.AddSphere(0x2061, sphereId: 0x12, count: 4, behaviour: 2, activates: 0, range: 0x20, special: 14); kernel[0x2061] = "Friend Sphere";

            board.AddSphere(0x205f, sphereId: 0x1c, count: 6, behaviour: 2, activates: 0, range: 1, special: 23); kernel[0x205f] = "Clear Sphere";
            board.AddSphere(0x205e, sphereId: 0x0e, count: 1, behaviour: 2, activates: 0, range: 1, special: 5); kernel[0x205e] = "Luck Sphere";
            board.AddSphere(0x2057, sphereId: 0x15, count: 7, behaviour: 2, activates: 0, range: 1, special: 16); kernel[0x2057] = "Strength Sphere";
            board.AddSphere(0x2055, sphereId: 0x0f, count: 3, behaviour: 2, activates: 0, range: 1, special: 6); kernel[0x2055] = "HP Sphere";
            board.AddSphere(0x2056, sphereId: 0x10, count: 2, behaviour: 2, activates: 0, range: 1, special: 7); kernel[0x2056] = "MP Sphere";
            board.AddSphere(0x2058, sphereId: 0x16, count: 4, behaviour: 2, activates: 0, range: 1, special: 17); kernel[0x2058] = "Defense Sphere";
            board.AddSphere(0x2059, sphereId: 0x17, count: 2, behaviour: 2, activates: 0, range: 1, special: 18); kernel[0x2059] = "Magic Sphere";
            board.AddSphere(0x205a, sphereId: 0x18, count: 3, behaviour: 2, activates: 0, range: 1, special: 19); kernel[0x205a] = "Magic Def Sphere";
            board.AddSphere(0x205b, sphereId: 0x19, count: 5, behaviour: 2, activates: 0, range: 1, special: 20); kernel[0x205b] = "Agility Sphere";
            board.AddSphere(0x205c, sphereId: 0x1a, count: 1, behaviour: 2, activates: 0, range: 1, special: 21); kernel[0x205c] = "Evasion Sphere";
            board.AddSphere(0x205d, sphereId: 0x1b, count: 2, behaviour: 2, activates: 0, range: 1, special: 22); kernel[0x205d] = "Accuracy Sphere";

            board.AddSphere(0x2054, sphereId: 0x0d, count: 1, behaviour: 2, activates: 0, range: 1, special: 4); kernel[0x2054] = "Lv. 4 Key Sphere";
            board.AddSphere(0x2051, sphereId: 0x0a, count: 12, behaviour: 2, activates: 0, range: 1, special: 1); kernel[0x2051] = "Lv. 1 Key Sphere";
            board.AddSphere(0x2053, sphereId: 0x0c, count: 4, behaviour: 2, activates: 0, range: 1, special: 3); kernel[0x2053] = "Lv. 3 Key Sphere";
            board.AddSphere(0x2052, sphereId: 0x0b, count: (byte)(includeZeroCounts ? 0 : 8), behaviour: 2, activates: 0, range: 1, special: 2); kernel[0x2052] = "Lv. 2 Key Sphere";

            board.AddSphere(0x2050, sphereId: 0x09, count: 1, behaviour: 1, activates: 0x07ff, range: 0x20, special: 0); kernel[0x2050] = "Master Sphere";
            board.AddSphere(0x204f, sphereId: 0x08, count: 6, behaviour: 1, activates: 0, range: 0x20, special: 11); kernel[0x204f] = "Blk Magic Sphere";
            board.AddSphere(0x204c, sphereId: 0x05, count: 2, behaviour: 1, activates: 0, range: 0x20, special: 8); kernel[0x204c] = "Special Sphere";
            board.AddSphere(0x204d, sphereId: 0x06, count: 1, behaviour: 1, activates: 0, range: 0x20, special: 9); kernel[0x204d] = "Skill Sphere";
            board.AddSphere(0x204e, sphereId: 0x07, count: (byte)(includeZeroCounts ? 0 : 3), behaviour: 1, activates: 0, range: 0x20, special: 10); kernel[0x204e] = "Wht Magic Sphere";
            board.AddSphere(0x204b, sphereId: 0x1d, count: 2, behaviour: 1, activates: 0, range: 0x20, special: 24); kernel[0x204b] = "Attribute Sphere";

            if (includeSyntheticModSphere)
            {
                board.AddSphere(0x2064, sphereId: 0x1e, count: 3, behaviour: 2, activates: 0, range: 1, special: 99);
                kernel[0x2064] = "Prism Sphere";
            }
        }

        private static List<VisualElement> VisibleExtraStockChips(VisualElement root)
        {
            var bar = root.Q<VisualElement>("sphere-extra-stock-bar");
            var result = new List<VisualElement>();
            if (bar == null) return result;
            for (int i = 0; i < bar.childCount; i++)
            {
                var child = bar[i];
                if (child.resolvedStyle.display != DisplayStyle.None && child.style.display.value != DisplayStyle.None)
                    result.Add(child);
            }
            return result;
        }

        [Test]
        public void ExtraSphereStockDiscoversFromItemDataHidesZeroOrdersStablyAndUpdatesKey()
        {
            var root = new VisualElement();
            using var view = new SphereGridView(root);
            var type = typeof(SphereGridView);
            var board = BuildTestBoard(view, actMask: 0x01);
            var text = BuildUiText("en", "Defense +3", "Accuracy +3");
            PopulateAllSphereKindsForTest(board, text, includeSyntheticModSphere: true, includeZeroCounts: true);
            type.GetField("_lastText", Any)!.SetValue(view, text);

            var extraBar = root.Q<VisualElement>("sphere-extra-stock-bar");
            Assert.That(extraBar, Is.Not.Null, "top bar must expose a second stock chip container for non-basic spheres");

            var renderTop = type.GetMethod("RenderTopBar", Any)!;
            var topKeyField = type.GetField("_topBarKey", Any)!;
            renderTop.Invoke(view, new object[] { 0 });

            var chips = VisibleExtraStockChips(root);
            // 25 standard non-basic spheres + 1 synthetic sphere - 2 zero-count spheres = 24 visible chips.
            Assert.That(chips.Count, Is.EqualTo(24), "must show every held non-basic sphere (including data-discovered unknown kinds) and hide 0-count spheres");

            var texts = new List<string>(chips.Count);
            foreach (var c in chips)
                texts.Add(c.Q<Label>()!.text);

            // Stable grouped order: Special (Spe, Ski, BlkM, Att, Mas; WhtM hidden at 0) -> Key (Lv1, Lv3, Lv4; Lv2 hidden at 0)
            // -> Attribute (HP, MP, Str, Def, Mag, MDef, Agi, Eva, Acc, Luck, Cle) -> Movement (Ret, Fri, Tel, Warp) -> Other (Pri).
            string[] expected =
            {
                "Spe 2", "Ski 1", "BlkM 6", "Att 2", "Mas 1",
                "Lv1 12", "Lv3 4", "Lv4 1",
                "HP 3", "MP 2", "Str 7", "Def 4", "Mag 2", "MDef 3", "Agi 5", "Eva 1", "Acc 2", "Luck 1", "Cle 6",
                "Ret 5", "Fri 4", "Tel 3", "Warp 2",
                "Pri 3",
            };
            Assert.That(texts, Is.EqualTo(expected), "extra sphere chips must be grouped Special / Key / Attribute / Movement / Other in stable order");

            // Settled call must allocate 0 bytes.
            long beforeAlloc = GC.GetAllocatedBytesForCurrentThread();
            renderTop.Invoke(view, new object[] { 0 });
            long settledAlloc = GC.GetAllocatedBytesForCurrentThread() - beforeAlloc;
            Assert.That(settledAlloc, Is.EqualTo(0L), "settled RenderTopBar must allocate 0 bytes");

            // Decrementing a held extra sphere updates the redraw key and displayed count live.
            ulong keyBefore = (ulong)topKeyField.GetValue(view)!;
            Assert.That(board.TryFindSphere(0x2051, out int lv1Idx), Is.True);
            board.Spheres[lv1Idx].Count = 11;
            renderTop.Invoke(view, new object[] { 0 });
            ulong keyAfterDrop = (ulong)topKeyField.GetValue(view)!;
            Assert.That(keyAfterDrop, Is.Not.EqualTo(keyBefore), "using a non-basic sphere must invalidate the top-bar redraw key");
            Assert.That(VisibleExtraStockChips(root)[5].Q<Label>()!.text, Is.EqualTo("Lv1 11"));

            // Using the last sphere hides that chip immediately.
            Assert.That(board.TryFindSphere(0x204d, out int skillIdx), Is.True);
            board.Spheres[skillIdx].Count = 0;
            renderTop.Invoke(view, new object[] { 0 });
            Assert.That(VisibleExtraStockChips(root).Count, Is.EqualTo(23), "dropping a sphere count to 0 must hide its chip");

            // Hovering an extra sphere chip displays the full game name + count tooltip.
            var hoverMethod = type.GetMethod("HoverStockChipForTest", Any);
            Assert.That(hoverMethod, Is.Not.Null, "SphereGridView should expose HoverStockChipForTest for tooltip verification");
            hoverMethod!.Invoke(view, new object[] { 0x2051 });
            var tooltip = root.Q<VisualElement>("sphere-stock-tooltip");
            Assert.That(tooltip, Is.Not.Null, "sphere stock tooltip element must exist");
            Assert.That(tooltip!.style.display.value, Is.Not.EqualTo(DisplayStyle.None), "tooltip must show when hovering a stock chip");
            var tipLabel = tooltip.Q<Label>("sphere-stock-tooltip-text");
            Assert.That(tipLabel, Is.Not.Null);
            Assert.That(tipLabel!.text, Does.Contain("Lv. 1 Key Sphere").And.Contain("11"));

            // Dropping the hovered sphere's count to 0 hides the tooltip even when another sphere shifts into the same pooled chip slot.
            board.Spheres[lv1Idx].Count = 0;
            renderTop.Invoke(view, new object[] { 0 });
            Assert.That(tooltip.style.display.value, Is.EqualTo(DisplayStyle.None),
                "tooltip must hide when the hovered sphere drops to 0 instead of morphing into the shifted pooled slot");
        }

        [Test]
        public void ExtraSphereStockNeverOverlapsHeaderStatsPanelOrToolbarAcrossViewports()
        {
            using var host = new LayoutHost();
            using var view = new SphereGridView(host.Root);
            var type = typeof(SphereGridView);
            var sgRoot = host.Root.Q<VisualElement>("sphere-grid")!;
            Ui.Show(sgRoot, true);

            var board = BuildTestBoard(view, actMask: 0x7f);
            var text = BuildUiText("en", "Defense +3", "Accuracy +3");
            PopulateAllSphereKindsForTest(board, text, includeSyntheticModSphere: false, includeZeroCounts: false);

            var snap = new Snapshot();
            snap.Save.Valid = true;
            snap.Save.Members.Add(new PartyMember
            {
                MaxHp = 6430,
                MaxMp = 213,
                Stats = new byte[] { 82, 53, 7, 13, 44, 17, 34, 20 },
            });
            type.GetField("_lastSnapshot", Any)!.SetValue(view, snap);
            type.GetField("_lastText", Any)!.SetValue(view, text);
            type.GetField("_open", Any)!.SetValue(view, true);

            var renderTop = type.GetMethod("RenderTopBar", Any)!;
            var renderStats = type.GetMethod("RenderStats", Any)!;
            renderTop.Invoke(view, new object[] { 0 });
            renderStats.Invoke(view, new object[] { snap, 0 });

            var topBar = host.Root.Q<VisualElement>("sphere-topbar")!;
            var header = topBar.Q<VisualElement>("sphere-topbar-header")!;
            var stats = host.Root.Q<VisualElement>("sphere-stats")!;
            var extraBar = host.Root.Q<VisualElement>("sphere-extra-stock-bar");
            Assert.That(extraBar, Is.Not.Null, "sphere-extra-stock-bar must exist");
            var dockArea = host.Root.Q<VisualElement>("sphere-dock-area")!;
            var panelBox = host.Root.Q<VisualElement>("sphere-panel")!;
            var inspectorBox = host.Root.Q<VisualElement>("sphere-inspector")!;
            var toolbar = host.Root.Q<VisualElement>("sphere-toolbar")!;
            Ui.Show(panelBox, true);
            Ui.Show(inspectorBox, true);

            var viewports = new (string Name, int W, int H, float Scale)[]
            {
                ("1280x720@100", 1280, 720, 1.0f),
                ("1280x720@162", 1280, 720, 1.62f),
                ("1920x1080@100", 1920, 1080, 1.0f),
                ("2560x1080@100", 2560, 1080, 1.0f),
                ("2625x1347@100", 2625, 1347, 1.0f),
                ("1024x768@162", 1024, 768, 1.62f),
            };

            foreach (var vp in viewports)
            {
                host.LayoutAt(vp.W, vp.H, vp.Scale, view);

                var chips = VisibleExtraStockChips(host.Root);
                Assert.That(chips.Count, Is.EqualTo(25), $"{vp.Name}: expected all 25 extra sphere chips");

                Rect topR = topBar.worldBound;
                Rect hdrR = header.worldBound;
                Rect statR = stats.worldBound;
                Rect dockR = dockArea.worldBound;
                Rect panelR = panelBox.worldBound;
                Rect inspR = inspectorBox.worldBound;
                Rect toolR = toolbar.worldBound;

                Assert.That(topR.yMax, Is.LessThanOrEqualTo(dockR.yMin + 1f),
                    $"{vp.Name}: top bar overlapped dock area (top={topR}, dock={dockR})");
                Assert.That(topR.yMax, Is.LessThanOrEqualTo(panelR.yMin + 1f),
                    $"{vp.Name}: top bar overlapped Use Sphere panel (top={topR}, panel={panelR})");
                Assert.That(topR.yMax, Is.LessThanOrEqualTo(inspR.yMin + 1f),
                    $"{vp.Name}: top bar overlapped Inspector card (top={topR}, insp={inspR})");
                Assert.That(topR.yMax, Is.LessThan(toolR.yMin),
                    $"{vp.Name}: top bar overlapped bottom toolbar (top={topR}, toolbar={toolR})");
                Assert.That(dockR.yMax, Is.LessThanOrEqualTo(toolR.yMin + 1f),
                    $"{vp.Name}: dock area pushed into bottom toolbar (dock={dockR}, toolbar={toolR})");

                for (int i = 0; i < chips.Count; i++)
                {
                    Rect cr = chips[i].worldBound;
                    var lbl = chips[i].Q<Label>()!;
                    Assert.That(lbl.worldBound.height, Is.LessThan(24f),
                        $"{vp.Name}: chip '{lbl.text}' wrapped mid-label (label={lbl.worldBound})");
                    Assert.That(cr.xMin, Is.GreaterThanOrEqualTo(topR.xMin - 1f),
                        $"{vp.Name}: chip '{lbl.text}' overflowed left of top bar (chip={cr}, top={topR})");
                    Assert.That(cr.xMax, Is.LessThanOrEqualTo(topR.xMax + 1f),
                        $"{vp.Name}: chip '{lbl.text}' overflowed right of top bar (chip={cr}, top={topR})");
                    Assert.That(cr.yMin, Is.GreaterThanOrEqualTo(hdrR.yMax - 1f),
                        $"{vp.Name}: chip '{lbl.text}' overlapped header row (chip={cr}, header={hdrR})");
                    Assert.That(cr.yMax, Is.LessThanOrEqualTo(topR.yMax + 1f),
                        $"{vp.Name}: chip '{lbl.text}' overflowed bottom of top bar (chip={cr}, top={topR})");

                    bool clearRightOfStats = cr.xMin >= statR.xMax - 1f;
                    bool clearBelowStats = cr.yMin >= statR.yMax - 1f;
                    Assert.That(clearRightOfStats || clearBelowStats, Is.True,
                        $"{vp.Name}: chip '{lbl.text}' overlapped stats row (chip={cr}, stats={statR})");

                    for (int j = i + 1; j < chips.Count; j++)
                    {
                        Rect other = chips[j].worldBound;
                        bool overlap = cr.xMin < other.xMax - 1f && cr.xMax > other.xMin + 1f
                            && cr.yMin < other.yMax - 1f && cr.yMax > other.yMin + 1f;
                        Assert.That(overlap, Is.False,
                            $"{vp.Name}: chips {i} ('{lbl.text}') and {j} overlapped ({cr} vs {other})");
                    }
                }
            }

            // At 1920x1080 and 2560x1080 with 10 held spheres, the extra row sits right-aligned beside stats on row 2.
            for (int i = 0; i < board.SphereCount; i++)
                if (board.Spheres[i].ItemId > 0x2054) board.Spheres[i].Count = 0;
            renderTop.Invoke(view, new object[] { 0 });
            foreach (var (name, w, h) in new[] { ("1920x1080", 1920, 1080), ("2560x1080", 2560, 1080) })
            {
                host.LayoutAt(w, h, 1.0f, view);
                var chips = VisibleExtraStockChips(host.Root);
                Assert.That(chips.Count, Is.EqualTo(10), name);
                Rect statR = stats.worldBound;
                Rect firstR = chips[0].worldBound;
                Rect lastR = chips[chips.Count - 1].worldBound;
                Assert.That(Mathf.Abs(firstR.yMin - statR.yMin), Is.LessThan(12f),
                    $"{name}: extra chips should sit beside the stats row when room exists (first={firstR}, stats={statR})");
                Assert.That(firstR.xMin, Is.GreaterThanOrEqualTo(statR.xMax - 1f),
                    $"{name}: extra chips must sit to the right of stats (first={firstR}, stats={statR})");
                Assert.That(topBar.worldBound.xMax - lastR.xMax, Is.LessThan(24f),
                    $"{name}: extra chips must be right-aligned (last={lastR}, topBar={topBar.worldBound})");
            }
        }

        [Test]
        public void SphereGridStockDerivesShortTagsAtRuntimeAcrossLanguagesAndMatchesBoardNodeColors()
        {
            // Verify Japanese suffix ("スフィア"), French prefix ("Sphère "), and German suffix ("-Sphäroid")
            // are stripped at runtime from game text with zero hardcoded strings.
            var jpBoard = new SphereGridBoard();
            jpBoard.ResetSynthetic(gridKind: 0, joinedMask: 0x01);
            jpBoard.AddSphere(0x2046, 0, 10, 1, 0x0103, 1, 0);
            jpBoard.AddSphere(0x2047, 1, 10, 1, 0x020c, 1, 0);
            jpBoard.AddSphere(0x2051, 0x0a, 5, 2, 0, 1, 1);
            jpBoard.AddSphere(0x2062, 0x13, 3, 2, 0, 0x20, 13);
            var jpText = BuildUiText("jp", "物理防御＋４", "命中＋３");
            var jpKernel = (Dictionary<int, string>)typeof(UiText).GetField("_kernel", Any)!.GetValue(jpText)!;
            jpKernel[0x2046] = "パワースフィア";
            jpKernel[0x2047] = "マナスフィア";
            jpKernel[0x2051] = "Lv1キースフィア";
            jpKernel[0x2062] = "テレポスフィア";

            SphereGridStock.FindCommonSphereAffix(jpText, jpBoard, out string jpPre, out string jpSuf);
            Assert.That(jpPre, Is.EqualTo(""));
            Assert.That(jpSuf, Is.EqualTo("スフィア"));
            Assert.That(SphereGridStock.ShortTag(jpKernel[0x2051], in jpBoard.Spheres[2], jpPre, jpSuf), Is.EqualTo("Lv1"));
            Assert.That(SphereGridStock.ShortTag(jpKernel[0x2062], in jpBoard.Spheres[3], jpPre, jpSuf), Is.EqualTo("テレポ"));

            var frBoard = new SphereGridBoard();
            frBoard.ResetSynthetic(gridKind: 0, joinedMask: 0x01);
            frBoard.AddSphere(0x2046, 0, 10, 1, 0x0103, 1, 0);
            frBoard.AddSphere(0x2047, 1, 10, 1, 0x020c, 1, 0);
            frBoard.AddSphere(0x2051, 0x0a, 4, 2, 0, 1, 1);
            frBoard.AddSphere(0x2060, 0x11, 2, 2, 0, 0x20, 12);
            var frText = BuildUiText("fr", "Défense +3", "Précision +3");
            var frKernel = (Dictionary<int, string>)typeof(UiText).GetField("_kernel", Any)!.GetValue(frText)!;
            frKernel[0x2046] = "Sphère Force";
            frKernel[0x2047] = "Sphère Magie";
            frKernel[0x2051] = "Sphère Clé Niv. 1";
            frKernel[0x2060] = "Sphère Retour";

            SphereGridStock.FindCommonSphereAffix(frText, frBoard, out string frPre, out string frSuf);
            Assert.That(frPre, Is.EqualTo("Sphère "));
            Assert.That(frSuf, Is.EqualTo(""));
            Assert.That(SphereGridStock.ShortTag(frKernel[0x2051], in frBoard.Spheres[2], frPre, frSuf), Is.EqualTo("Niv1"));
            Assert.That(SphereGridStock.ShortTag(frKernel[0x2060], in frBoard.Spheres[3], frPre, frSuf), Is.EqualTo("Ret"));

            // Board-matched node colours for every lock, ability-special, and stat-creating sphere.
            Assert.That(SphereGridStock.Classify(new BoardSphere { ItemId = 0x2051, Behaviour = 2, Special = 1 }).Color,
                Is.EqualTo(SphereGridIconAtlas.GlyphColor(0x12)));
            Assert.That(SphereGridStock.Classify(new BoardSphere { ItemId = 0x2054, Behaviour = 2, Special = 4 }).Color,
                Is.EqualTo(SphereGridIconAtlas.GlyphColor(0x10)));
            Assert.That(SphereGridStock.Classify(new BoardSphere { ItemId = 0x2055, Behaviour = 2, Special = 6 }).Color,
                Is.EqualTo(SphereGridIconAtlas.GlyphColor(0x0a)));
            Assert.That(SphereGridStock.Classify(new BoardSphere { ItemId = 0x2057, Behaviour = 2, Special = 16 }).Color,
                Is.EqualTo(SphereGridIconAtlas.GlyphColor(0x02)));
            Assert.That(SphereGridStock.Classify(new BoardSphere { ItemId = 0x204f, Behaviour = 1, Range = 0x20, Special = 11 }).Color,
                Is.EqualTo(SphereGridIconAtlas.GlyphColor(0x0d)));
        }

        [Test]
        public void SphereGridStockHandlesMultiWordPrefixFallbackFullWidthKeysAndAccentedLatin()
        {
            // 1. Romance-style multi-word prefix on basic activators ("Orbe de ") where other spheres omit the
            //    preposition ("Orbe Def. física", "Orbe Def. mágica", "Orbe especial"): must fall back to the
            //    first-word prefix ("Orbe ") instead of leaving the prefix attached and colliding tags.
            var esBoard = new SphereGridBoard();
            esBoard.ResetSynthetic(gridKind: 0, joinedMask: 0x01);
            esBoard.AddSphere(0x2046, 0, 10, 1, 0x0103, 1, 0);
            esBoard.AddSphere(0x2047, 1, 10, 1, 0x020c, 1, 0);
            esBoard.AddSphere(0x204c, 5, 2, 1, 0, 0x20, 8);
            esBoard.AddSphere(0x2055, 0x0f, 3, 2, 0, 1, 6);
            esBoard.AddSphere(0x2058, 0x16, 4, 2, 0, 1, 17);
            esBoard.AddSphere(0x205a, 0x18, 2, 2, 0, 1, 19);
            esBoard.AddSphere(0x205c, 0x1a, 1, 2, 0, 1, 21);
            var esText = BuildUiText("sp", "Defensa +3", "Puntería +3");
            var esKernel = (Dictionary<int, string>)typeof(UiText).GetField("_kernel", Any)!.GetValue(esText)!;
            esKernel[0x2046] = "Orbe de vigor";
            esKernel[0x2047] = "Orbe de magia";
            esKernel[0x204c] = "Orbe especial";
            esKernel[0x2055] = "Orbe de VIT";
            esKernel[0x2058] = "Orbe Def. física";
            esKernel[0x205a] = "Orbe Def. mágica";
            esKernel[0x205c] = "Orbe de Evasión";

            SphereGridStock.FindCommonSphereAffix(esText, esBoard, out string esPre, out string esSuf);
            Assert.That(esSuf, Is.EqualTo(""));
            string espTag = SphereGridStock.ShortTag(esKernel[0x204c], in esBoard.Spheres[2], esPre, esSuf);
            string vitTag = SphereGridStock.ShortTag(esKernel[0x2055], in esBoard.Spheres[3], esPre, esSuf);
            string defFTag = SphereGridStock.ShortTag(esKernel[0x2058], in esBoard.Spheres[4], esPre, esSuf);
            string defMTag = SphereGridStock.ShortTag(esKernel[0x205a], in esBoard.Spheres[5], esPre, esSuf);
            string evaTag = SphereGridStock.ShortTag(esKernel[0x205c], in esBoard.Spheres[6], esPre, esSuf);
            Assert.That(espTag, Is.EqualTo("esp"), "must strip first-word prefix when preposition is absent");
            Assert.That(vitTag, Is.EqualTo("VIT"), "must strip full multi-word prefix including preposition");
            Assert.That(defFTag, Is.EqualTo("DefF"));
            Assert.That(defMTag, Is.EqualTo("DefM"));
            Assert.That(defFTag, Is.Not.EqualTo(defMTag), "physical and magic defense tags must never collide");
            Assert.That(evaTag, Is.EqualTo("Eva"), "accented Latin single words must abbreviate to 3 chars like ASCII Latin");

            // 2. Full-width CJK key spheres (U+FF2C/FF56/FF0E/FF11..FF14): ExtractKeyTag must recognize full-width
            //    digits and full-width dot/letters so JP/KR/CH key chips render compactly as "Lv1".."Lv4".
            var key1 = new BoardSphere { ItemId = 0x2051, Behaviour = 2, Special = 1 };
            var key4 = new BoardSphere { ItemId = 0x2054, Behaviour = 2, Special = 4 };
            Assert.That(SphereGridStock.ShortTag("Ｌｖ．１キー珠", in key1, "", "珠"), Is.EqualTo("Lv1"));
            Assert.That(SphereGridStock.ShortTag("Ｌｖ．４關鍵光球", in key4, "", "光球"), Is.EqualTo("Lv4"));

            // 3. Wide CJK stems still keep up to 4 characters intact (distinct from Latin accents).
            var statCjk = new BoardSphere { ItemId = 0x2058, Behaviour = 2, Special = 17 };
            Assert.That(SphereGridStock.ShortTag("物理防御珠", in statCjk, "", "珠"), Is.EqualTo("物理防御"));
            Assert.That(SphereGridStock.ShortTag("물리방어구", in statCjk, "", "구"), Is.EqualTo("물리방어"));

            // 4. FindCommonSphereAffix intersects all ordinary activators, not just the first two.
            var allBoard = new SphereGridBoard();
            allBoard.ResetSynthetic(gridKind: 0, joinedMask: 0x01);
            allBoard.AddSphere(0x2046, 0, 5, 1, 0x0103, 1, 0);
            allBoard.AddSphere(0x2047, 1, 5, 1, 0x020c, 1, 0);
            allBoard.AddSphere(0x2048, 2, 5, 1, 0x00d0, 1, 0);
            var allText = BuildUiText("en", "Defense +3", "Accuracy +3");
            var allKernel = (Dictionary<int, string>)typeof(UiText).GetField("_kernel", Any)!.GetValue(allText)!;
            allKernel[0x2046] = "Alpha Bonus Orb";
            allKernel[0x2047] = "Beta Bonus Orb";
            allKernel[0x2048] = "Gamma Orb";
            SphereGridStock.FindCommonSphereAffix(allText, allBoard, out string allPre, out string allSuf);
            Assert.That(allPre, Is.EqualTo(""));
            Assert.That(allSuf, Is.EqualTo(" Orb"), "must intersect across all ordinary activators");
        }

        [Test]
        public void StockTooltipFollowsHorizontallyShiftedChipHandlesLiveGainAndClearsHiddenPool()
        {
            using var host = new LayoutHost();
            using var view = new SphereGridView(host.Root);
            var type = typeof(SphereGridView);
            var sgRoot = host.Root.Q<VisualElement>("sphere-grid")!;
            Ui.Show(sgRoot, true);

            var board = BuildTestBoard(view, actMask: 0x7f);
            var text = BuildUiText("en", "Defense +3", "Accuracy +3");
            PopulateAllSphereKindsForTest(board, text, includeSyntheticModSphere: false, includeZeroCounts: false);
            // Keep 12 held extra spheres so row 2 stays a single line beside stats at 1920x1080@100%.
            for (int i = 0; i < board.SphereCount; i++)
            {
                int id = board.Spheres[i].ItemId;
                if (id > 0x2056 && id != 0x2060 && id != 0x2061)
                    board.Spheres[i].Count = 0;
            }

            var snap = new Snapshot();
            snap.Save.Valid = true;
            snap.Save.Members.Add(new PartyMember
            {
                MaxHp = 6430, MaxMp = 213,
                Stats = new byte[] { 82, 53, 7, 13, 44, 17, 34, 20 },
            });
            type.GetField("_lastSnapshot", Any)!.SetValue(view, snap);
            type.GetField("_lastText", Any)!.SetValue(view, text);
            type.GetField("_open", Any)!.SetValue(view, true);

            var renderTop = type.GetMethod("RenderTopBar", Any)!;
            var renderStats = type.GetMethod("RenderStats", Any)!;
            renderTop.Invoke(view, new object[] { 0 });
            renderStats.Invoke(view, new object[] { snap, 0 });
            host.LayoutAt(1920, 1080, 1.0f, view);

            var tooltip = host.Root.Q<VisualElement>("sphere-stock-tooltip")!;
            var tipLabel = tooltip.Q<Label>("sphere-stock-tooltip-text")!;
            var extraBar = host.Root.Q<VisualElement>("sphere-extra-stock-bar")!;
            var topBar = host.Root.Q<VisualElement>("sphere-topbar")!;
            float topHBefore = topBar.worldBound.height;

            // Hover chip 0 (0x204c Special Sphere, count 2).
            Assert.That(view.HoverStockChipForTest(0x204c), Is.True);
            host.LayoutAt(1920, 1080, 1.0f, view);
            Rect chip0Before = extraBar[0].worldBound;
            Rect tipBefore = tooltip.worldBound;
            Assert.That(Mathf.Abs(tipBefore.xMin - chip0Before.xMin), Is.LessThan(2f),
                $"tooltip should align with hovered chip before shift (tip={tipBefore}, chip={chip0Before})");

            // Drop several LATER spheres to 0 so chip 0 stays 0x204c on the same 1-line top bar,
            // shifting right under justify-content: flex-end without changing _topBar's outer height/width.
            int[] toDrop = { 0x2055, 0x2056, 0x2060, 0x2061 };
            foreach (int id in toDrop)
            {
                Assert.That(board.TryFindSphere(id, out int idx), Is.True);
                board.Spheres[idx].Count = 0;
            }
            renderTop.Invoke(view, new object[] { 0 });
            host.LayoutAt(1920, 1080, 1.0f, view);

            Assert.That(Mathf.Abs(topBar.worldBound.height - topHBefore), Is.LessThan(1f),
                "top bar outer height should remain unchanged on single-line shift");
            Rect chip0After = extraBar[0].worldBound;
            Rect tipAfter = tooltip.worldBound;
            Assert.That(chip0After.xMin - chip0Before.xMin, Is.GreaterThan(80f),
                $"right-aligned chip 0 should have shifted right when later chips disappeared (before={chip0Before}, after={chip0After})");
            Assert.That(Mathf.Abs(tipAfter.xMin - chip0After.xMin), Is.LessThan(2f),
                $"tooltip must reposition when hovered chip shifts horizontally without top-bar resize (tip={tipAfter}, chip={chip0After})");

            // Live sphere gain: gain count on hovered sphere (2 -> 5) and gain a previously-hidden sphere (0 -> 3).
            Assert.That(board.TryFindSphere(0x204c, out int speIdx), Is.True);
            Assert.That(board.TryFindSphere(0x2062, out int telIdx), Is.True);
            board.Spheres[speIdx].Count = 5;
            board.Spheres[telIdx].Count = 3;
            renderTop.Invoke(view, new object[] { 0 });
            host.LayoutAt(1920, 1080, 1.0f, view);
            Assert.That(tipLabel.text, Does.Contain("Special Sphere").And.Contain("5"),
                "hovered tooltip must update count live when sphere is gained");
            Assert.That(view.ExtraStockLabelAt(view.ExtraStockCount - 1), Is.EqualTo("Tel 3"),
                "newly gained non-basic sphere must appear immediately");
            Assert.That(Mathf.Abs(tooltip.worldBound.xMin - extraBar[0].worldBound.xMin), Is.LessThan(2f),
                "tooltip must track chip 0 shifting left when a later sphere is gained");

            // Steady-state RenderTopBar while hovering a chip allocates 0 bytes.
            long allocBefore = GC.GetAllocatedBytesForCurrentThread();
            renderTop.Invoke(view, new object[] { 0 });
            long allocSteady = GC.GetAllocatedBytesForCurrentThread() - allocBefore;
            Assert.That(allocSteady, Is.EqualTo(0L), "steady-state RenderTopBar while hovering a stock chip must allocate 0 bytes");

            // Hidden pooled chips must not retain stale item IDs.
            var extraChipsField = type.GetField("_extraStockChips", Any)!;
            var extraChipsArr = (Array)extraChipsField.GetValue(view)!;
            var hiddenChip = extraChipsArr.GetValue(view.ExtraStockCount)!;
            int hiddenItemId = (int)hiddenChip.GetType().GetProperty("ItemId", Any)!.GetValue(hiddenChip)!;
            Assert.That(hiddenItemId, Is.EqualTo(0), "hidden pooled stock chip must clear its ItemId");

            // Gaining an earlier sphere shifts pooled slots -> tooltip must hide instead of showing a stale item.
            Assert.That(board.TryFindSphere(0x204e, out int whtIdx), Is.True);
            board.Spheres[whtIdx].Count = 0;
            renderTop.Invoke(view, new object[] { 0 });
            Assert.That(view.HoverStockChipForTest(0x204f), Is.True);
            board.Spheres[whtIdx].Count = 2;
            renderTop.Invoke(view, new object[] { 0 });
            Assert.That(tooltip.style.display.value, Is.EqualTo(DisplayStyle.None),
                "tooltip must hide when gaining an earlier sphere shifts the hovered pooled slot to another item");
        }

        [Test]
        public void ExtraSphereStockLayoutMatrixBothLooksAllViewportsAndFooterToolbar()
        {
            using var host = new LayoutHost();
            using var view = new SphereGridView(host.Root);
            var type = typeof(SphereGridView);
            var sgRoot = host.Root.Q<VisualElement>("sphere-grid")!;
            Ui.Show(sgRoot, true);

            var board = BuildTestBoard(view, actMask: 0x7f);
            var text = BuildUiText("en", "Defense +3", "Accuracy +3");
            PopulateAllSphereKindsForTest(board, text, includeSyntheticModSphere: false, includeZeroCounts: false);

            var snap = new Snapshot();
            snap.Save.Valid = true;
            for (int c = 0; c < SphereGridBoard.MaxCharacters; c++)
            {
                snap.Save.Members.Add(new PartyMember
                {
                    MaxHp = 6430, MaxMp = 213,
                    Stats = new byte[] { 82, 53, 7, 13, 44, 17, 34, 20 },
                });
            }
            type.GetField("_lastSnapshot", Any)!.SetValue(view, snap);
            type.GetField("_lastText", Any)!.SetValue(view, text);
            type.GetField("_open", Any)!.SetValue(view, true);

            var renderTop = type.GetMethod("RenderTopBar", Any)!;
            var renderStats = type.GetMethod("RenderStats", Any)!;
            var renderFooter = type.GetMethod("RenderFooter", Any)!;
            renderTop.Invoke(view, new object[] { 0 });
            renderStats.Invoke(view, new object[] { snap, 0 });
            renderFooter.Invoke(view, new object[] { snap, text, 0, 1, false });

            var topBar = host.Root.Q<VisualElement>("sphere-topbar")!;
            var header = topBar.Q<VisualElement>("sphere-topbar-header")!;
            var hero = header.Q(className: "sg-hero")!;
            var partyBar = header.Q(className: "sg-party-bar")!;
            var stockBar = header.Q(className: "sg-stock-bar")!;
            var stats = host.Root.Q<VisualElement>("sphere-stats")!;
            var dockArea = host.Root.Q<VisualElement>("sphere-dock-area")!;
            var panelBox = host.Root.Q<VisualElement>("sphere-panel")!;
            var inspectorBox = host.Root.Q<VisualElement>("sphere-inspector")!;
            var footerLeft = host.Root.Q<VisualElement>("sphere-title")!;
            var toolbar = host.Root.Q<VisualElement>("sphere-toolbar")!;
            Ui.Show(panelBox, true);
            Ui.Show(inspectorBox, true);

            var sizes = new (int W, int H)[] { (1280, 720), (1920, 1080), (2560, 1080), (1024, 768) };
            float[] scales = { 1.0f, InterfaceScale.Max };
            bool[] looks = { false, true };

            foreach (bool classic in looks)
            {
                sgRoot.EnableInClassList("sg-classic", classic);
                string lookName = classic ? "Classic" : "Remastered";
                foreach (var (w, h) in sizes)
                {
                    foreach (float scale in scales)
                    {
                        string tag = $"{lookName} {w}x{h}@{Mathf.RoundToInt(scale * 100)}%";
                        host.LayoutAt(w, h, scale, view);

                        var chips = VisibleExtraStockChips(host.Root);
                        Assert.That(chips.Count, Is.EqualTo(25), $"{tag}: all 25 extra spheres must be visible");

                        Rect topR = topBar.worldBound;
                        Rect hdrR = header.worldBound;
                        Rect heroR = hero.worldBound;
                        Rect partyR = partyBar.worldBound;
                        Rect basicR = stockBar.worldBound;
                        Rect statR = stats.worldBound;
                        Rect dockR = dockArea.worldBound;
                        Rect panelR = panelBox.worldBound;
                        Rect inspR = inspectorBox.worldBound;
                        Rect footR = footerLeft.worldBound;
                        Rect toolR = toolbar.worldBound;

                        // Row 1 header elements never overlap each other.
                        Assert.That(heroR.xMax, Is.LessThanOrEqualTo(partyR.xMin + 1f),
                            $"{tag}: hero overlapped party pills (hero={heroR}, party={partyR})");
                        Assert.That(partyR.xMax, Is.LessThanOrEqualTo(basicR.xMin + 1f),
                            $"{tag}: party pills overlapped basic stock bar (party={partyR}, basic={basicR})");
                        Assert.That(basicR.xMax, Is.LessThanOrEqualTo(topR.xMax + 1f),
                            $"{tag}: basic stock bar overflowed top bar (basic={basicR}, top={topR})");

                        // Top bar clears docks, panels, inspector, footer and toolbar.
                        Assert.That(topR.yMax, Is.LessThanOrEqualTo(dockR.yMin + 1f),
                            $"{tag}: top bar overlapped dock area (top={topR}, dock={dockR})");
                        Assert.That(topR.yMax, Is.LessThanOrEqualTo(panelR.yMin + 1f),
                            $"{tag}: top bar overlapped Use Sphere panel (top={topR}, panel={panelR})");
                        Assert.That(topR.yMax, Is.LessThanOrEqualTo(inspR.yMin + 1f),
                            $"{tag}: top bar overlapped Inspector (top={topR}, insp={inspR})");
                        Assert.That(dockR.yMax, Is.LessThanOrEqualTo(toolR.yMin + 1f),
                            $"{tag}: dock area pushed into bottom toolbar (dock={dockR}, toolbar={toolR})");
                        Assert.That(footR.xMax, Is.LessThanOrEqualTo(toolR.xMin + 1f),
                            $"{tag}: footer overlapped bottom toolbar (footer={footR}, toolbar={toolR})");

                        for (int i = 0; i < chips.Count; i++)
                        {
                            Rect cr = chips[i].worldBound;
                            Assert.That(cr.xMin, Is.GreaterThanOrEqualTo(topR.xMin - 1f), $"{tag}: chip {i} left overflow");
                            Assert.That(cr.xMax, Is.LessThanOrEqualTo(topR.xMax + 1f), $"{tag}: chip {i} right overflow");
                            Assert.That(cr.yMin, Is.GreaterThanOrEqualTo(hdrR.yMax - 1f), $"{tag}: chip {i} overlapped header");
                            Assert.That(cr.yMax, Is.LessThanOrEqualTo(topR.yMax + 1f), $"{tag}: chip {i} bottom overflow");
                            bool clearRight = cr.xMin >= statR.xMax - 1f;
                            bool clearBelow = cr.yMin >= statR.yMax - 1f;
                            Assert.That(clearRight || clearBelow, Is.True,
                                $"{tag}: chip {i} overlapped stats (chip={cr}, stats={statR})");
                        }
                    }
                }
            }
        }

        [Test]
        public void LongSweepInspectorCapsWidthAndClearsCenterToastAcrossAspectRatiosAndScales()
        {
            using var host = new LayoutHost();
            using var view = new SphereGridView(host.Root);
            var type = typeof(SphereGridView);
            var sgRoot = host.Root.Q<VisualElement>("sphere-grid")!;
            Ui.Show(sgRoot, true);

            var board = (SphereGridBoard)type.GetField("_board", Any)!.GetValue(view)!;
            board.ResetSynthetic(gridKind: 0, joinedMask: 0x03);
            board.SetKind(0, bits: 0x0000, amount: 0, glyph: 0x01); // Empty
            board.SetKind(1, bits: 0x0100, amount: 4, glyph: 0x0a); // HP +200
            board.SetKind(2, bits: 0x0200, amount: 4, glyph: 0x0b); // MP +20
            board.SetKind(3, bits: 0x0001, amount: 4, glyph: 0x02); // Strength +4
            board.SetKind(4, bits: 0x0002, amount: 3, glyph: 0x04); // Defense +3
            board.SetKind(5, bits: 0x0004, amount: 4, glyph: 0x03); // Magic +4
            board.SetKind(6, bits: 0x0008, amount: 3, glyph: 0x05); // Magic Def +3
            board.SetKind(7, bits: 0x0010, amount: 4, glyph: 0x09); // Agility +4
            board.SetKind(8, bits: 0x0040, amount: 2, glyph: 0x07); // Evasion +2
            board.SetKind(9, bits: 0x0080, amount: 3, glyph: 0x06); // Accuracy +3
            board.SetKind(10, bits: 0x0020, amount: 1, glyph: 0x08); // Luck +1
            board.SetKind(11, bits: 0x0400, amount: 0, command: 0x3001, glyph: 0x0f); // Ability

            board.AddNode(0, 0, kind: 0);
            for (int i = 1; i <= 22; i++)
                board.AddNode((short)(i * 25), 0, kind: (ushort)(1 + ((i - 1) % 11)));
            for (int i = 0; i < 22; i++)
                board.AddLink((ushort)i, (ushort)(i + 1));

            board.AddSphere(0x2046, sphereId: 0, count: 4, behaviour: 1, activates: 0x0103, range: 1, special: 0); // Power (short)
            board.AddSphere(0x2047, sphereId: 1, count: 10, behaviour: 1, activates: 0x020c, range: 1, special: 0);
            board.AddSphere(0x2048, sphereId: 2, count: 10, behaviour: 1, activates: 0x00d0, range: 1, special: 0);
            board.AddSphere(0x2049, sphereId: 3, count: 10, behaviour: 1, activates: 0x0400, range: 1, special: 0);
            board.AddSphere(0x204a, sphereId: 4, count: 0, behaviour: 1, activates: 0x0020, range: 1, special: 0); // Fortune (short)
            board.RebuildAdjacencyIfNeeded();
            board.CursorNode = 0;
            board.CurrentChr = 0;
            board.SetCharacter(0, 0, 30);

            var text = BuildUiText("en", "HP +200", "MP +20");
            var gridNames = (Dictionary<int, string>)typeof(UiText).GetField("_grid", Any)!.GetValue(text)!;
            gridNames[11] = "Spare Change";
            var kernel = (Dictionary<int, string>)typeof(UiText).GetField("_kernel", Any)!.GetValue(text)!;
            kernel[0x2046] = "Power Sphere";
            kernel[0x2047] = "Mana Sphere";
            kernel[0x2048] = "Speed Sphere";
            kernel[0x2049] = "Ability Sphere";
            kernel[0x204a] = "Fortune Sphere";
            type.GetField("_lastText", Any)!.SetValue(view, text);
            type.GetField("_open", Any)!.SetValue(view, true);

            view.InspectNodeForTest(22);
            type.GetMethod("ShowToast", Any)!.Invoke(view, new object[] { "Activated #9", 1.0 });

            var inspector = host.Root.Q<VisualElement>("sphere-inspector")!;
            var toastCard = host.Root.Q<VisualElement>(className: "sg-toast")!;
            var panelBox = host.Root.Q<VisualElement>("sphere-panel")!;
            var footerLeft = host.Root.Q<VisualElement>("sphere-title")!;
            var toolbar = host.Root.Q<VisualElement>("sphere-toolbar")!;
            Ui.Show(panelBox, true);

            var cases = new (int W, int H, float Scale, bool CheckToastClear)[]
            {
                (1920, 1080, 1.0f, true),
                (1920, 1080, InterfaceScale.Max, false),
                (2560, 1080, 1.0f, true),
                (2560, 1080, InterfaceScale.Max, false),
            };

            foreach (bool classic in new[] { false, true })
            {
                sgRoot.EnableInClassList("sg-classic", classic);
                string look = classic ? "Classic" : "Remastered";
                foreach (var (w, h, scale, checkToast) in cases)
                {
                    string tag = $"{look} {w}x{h}@{Mathf.RoundToInt(scale * 100)}%";
                    host.LayoutAt(w, h, scale, view);
                    Rect ir = inspector.worldBound;
                    Rect tr = toastCard.worldBound;
                    Rect pr = panelBox.worldBound;
                    Rect fr = footerLeft.worldBound;
                    Rect toolR = toolbar.worldBound;

                    Assert.That(ir.width, Is.LessThanOrEqualTo(622f),
                        $"{tag}: long grouped sweep inspector stretched too wide (insp={ir})");
                    if (checkToast)
                    {
                        Assert.That(ir.xMax, Is.LessThanOrEqualTo(tr.xMin - 4f),
                            $"{tag}: long sweep inspector overlapped center toast (insp={ir}, toast={tr})");
                    }
                    Assert.That(ir.xMax, Is.LessThanOrEqualTo(pr.xMin - 4f),
                        $"{tag}: inspector overlapped right panel (insp={ir}, panel={pr})");
                    Assert.That(fr.xMax, Is.LessThanOrEqualTo(toolR.xMin + 1f),
                        $"{tag}: footer overlapped toolbar with Command button (footer={fr}, toolbar={toolR})");
                }
            }
        }

        [Test]
        public void StopBeforeSkipLabelStaysOnOneLineInsideTheInspectorInBothLooksAtEveryScale()
        {
            // Lane B398 (review): "Stop before a skipped node (missing sphere)" is 12 px text with white-space: nowrap
            // in a box that hides its overflow, so a label wider than the inspector would be cut off, not wrapped. The
            // inspector's width is capped (620 at most, less beside a wide panel), so the real layout is laid out at
            // both ends of the Interface scale on four window shapes, in both looks, with the right panel narrow and
            // wide: the label stays one line and ends inside the inspector's padding.
            using var host = new LayoutHost();
            using var view = new SphereGridView(host.Root);
            var type = typeof(SphereGridView);
            var sgRoot = host.Root.Q<VisualElement>("sphere-grid")!;
            Ui.Show(sgRoot, true);

            // 0 (Empty) -> 1 (Strength +4, one Power held: lit) -> 2 (Strength +4, short) -> 3 (Magic +3): a sweep
            // to #3 skips or halts at #2, so the inspector shows the checkbox.
            var board = (SphereGridBoard)type.GetField("_board", Any)!.GetValue(view)!;
            board.ResetSynthetic(gridKind: 1, joinedMask: 0x01);
            board.SetKind(0, bits: 0x0000, amount: 0, glyph: 0x01); // Empty
            board.SetKind(1, bits: 0x0001, amount: 4, glyph: 0x02); // Strength +4 (Power)
            board.SetKind(2, bits: 0x0004, amount: 3, glyph: 0x03); // Magic +3 (Mana)
            board.AddNode(0, 0, kind: 0);
            board.AddNode(40, 0, kind: 1);
            board.AddNode(80, 0, kind: 1);
            board.AddNode(120, 0, kind: 2);
            board.AddLink(0, 1);
            board.AddLink(1, 2);
            board.AddLink(2, 3);
            board.SetCharacter(0, node: 0, slvAvail: 10);
            board.AddSphere(0x2046, sphereId: 0, count: 1, behaviour: 1, activates: 0x0103, range: 1, special: 0);
            board.AddSphere(0x2047, sphereId: 1, count: 5, behaviour: 1, activates: 0x020c, range: 1, special: 0);
            board.RebuildAdjacencyIfNeeded();

            var text = BuildUiText("en", "Strength +4", "Magic +3");
            type.GetField("_lastText", Any)!.SetValue(view, text);
            type.GetField("_open", Any)!.SetValue(view, true);

            var inspector = host.Root.Q<VisualElement>("sphere-inspector")!;
            var panelBox = host.Root.Q<VisualElement>("sphere-panel")!;
            Ui.Show(panelBox, true);
            view.InspectNodeForTest(3);

            var toggle = inspector.Q<Toggle>("sphere-stop-before-skip")!;
            var label = toggle.Q<Label>(className: "unity-toggle__text")!;
            var syncInspector = type.GetMethod("SyncInspectorMaxWidth", Any)!;

            var viewports = new (string Name, int W, int H)[]
            {
                ("1280x720", 1280, 720),
                ("1920x1080", 1920, 1080),
                ("1024x768", 1024, 768),
                ("3440x1440", 3440, 1440),
            };
            foreach (bool classic in new[] { false, true })
            {
                sgRoot.EnableInClassList("sg-classic", classic);
                foreach (bool wide in new[] { false, true })
                {
                    panelBox.EnableInClassList("sg-panel-wide", wide);
                    foreach (var vp in viewports)
                    {
                        foreach (float scale in new[] { 1.0f, InterfaceScale.Max })
                        {
                            string tag = $"{(classic ? "Classic" : "Remastered")} {vp.Name}@{Mathf.RoundToInt(scale * 100)}%"
                                + $" panel {(wide ? "wide" : "narrow")}";
                            host.LayoutAt(vp.W, vp.H, scale, view);
                            // The view re-caps the inspector when the panel's width changes; a class alone lays out
                            // without that, so ask for the cap here, then lay out with it.
                            syncInspector.Invoke(view, new object[] { -1f });
                            host.LayoutAt(vp.W, vp.H, scale, view);

                            Rect ir = inspector.worldBound;
                            Rect tr = toggle.worldBound;
                            Rect lr = label.worldBound;
                            float innerRight = ir.xMax - inspector.resolvedStyle.paddingRight
                                - inspector.resolvedStyle.borderRightWidth;
                            TestContext.WriteLine(
                                $"{tag}: label '{label.text}' {lr.width:0.#} x {lr.height:0.#}, checkbox {tr.width:0.#}, "
                                + $"inspector {ir.width:0.#}, {innerRight - lr.xMax:0.#} short of its inner edge");

                            Assert.That(toggle.resolvedStyle.display, Is.Not.EqualTo(DisplayStyle.None), $"{tag}: the checkbox is shown");
                            Assert.That(lr.width, Is.GreaterThan(50f), $"{tag}: the label was not laid out ({lr})");
                            Assert.That(lr.height, Is.LessThan(20f), $"{tag}: the label wrapped onto a second line ({lr})");
                            Assert.That(lr.xMax, Is.LessThanOrEqualTo(innerRight + 0.5f),
                                $"{tag}: the label runs past the inspector's padding and is cut off (label={lr}, inspector={ir})");
                            Assert.That(tr.xMax, Is.LessThanOrEqualTo(ir.xMax + 0.5f), $"{tag}: the checkbox overflows the inspector ({tr})");
                        }
                    }
                }
            }

            // Control: the same measurement sees a label too long for the box (eight copies stay one line and run
            // past its edge), so the checks above cannot pass on a label the inspector cuts off.
            string realLabel = toggle.text;
            string longLabel = realLabel;
            for (int i = 0; i < 3; i++) longLabel = longLabel + " " + longLabel;
            toggle.text = longLabel;
            host.LayoutAt(1024, 768, InterfaceScale.Max, view);
            Rect longRect = label.worldBound;
            Rect controlBox = inspector.worldBound;
            float controlRight = controlBox.xMax - inspector.resolvedStyle.paddingRight
                - inspector.resolvedStyle.borderRightWidth;
            Assert.That(longRect.height, Is.LessThan(20f), $"control: the long label stays one line ({longRect})");
            Assert.That(longRect.xMax, Is.GreaterThan(controlRight + 1f),
                $"control: eight labels must run past the inspector's edge (label={longRect}, inspector={controlBox})");
            toggle.text = realLabel;
        }

        // Lane B515 (sent back 2026-12-18): the statistics panel is one fixed-column grid. Every row
        // (parent types and expanded amount sub-rows) is at least one text line tall, bars share one
        // left/right x, counts share one right edge, "+N left" shares one right edge, nothing overlaps,
        // and the card is opaque enough to read over the grid -- at every resolution, scale and look.
        [Test]
        public void StatsPanelRowsUseOneGridAtAllResolutions()
        {
            using var host = new LayoutHost();
            using var view = new SphereGridView(host.Root);
            var type = typeof(SphereGridView);
            var sgRoot = host.Root.Q<VisualElement>("sphere-grid")!;
            Ui.Show(sgRoot, true);

            var board = (SphereGridBoard)type.GetField("_board", Any)!.GetValue(view)!;
            board.ResetSynthetic(gridKind: 0, joinedMask: 0x7f);
            board.SetKind(1, 0x0100, 4, 0, 0x0a); // HP +200
            board.SetKind(2, 0x0100, 6, 0, 0x0a); // HP +300
            board.SetKind(3, 0x0200, 2, 0, 0x0b); // MP +10
            board.SetKind(4, 0x0200, 4, 0, 0x0b); // MP +20
            board.SetKind(5, 0x0200, 8, 0, 0x0b); // MP +40
            board.SetKind(6, 0x0001, 1, 0, 0x02); // Strength +1
            board.SetKind(7, 0x0001, 4, 0, 0x02); // Strength +4
            board.SetKind(8, 0x0400, 0, 0x3001, 0x0c); // White Magic
            board.SetKind(9, 0x8000, 0, 0, 0x12); // Lv.1 lock
            for (int i = 0; i < 3; i++) board.AddNode((short)(i * 10), 0, 1, actMask: 0x01);
            board.AddNode(30, 0, 2);
            board.AddNode(40, 0, 3, actMask: 0x01);
            board.AddNode(50, 0, 4);
            board.AddNode(60, 0, 5);
            board.AddNode(70, 0, 6, actMask: 0x01);
            board.AddNode(80, 0, 7);
            board.AddNode(90, 0, 8, actMask: 0x01);
            board.AddNode(100, 0, 9);
            board.SetCharacter(0, 0, 5);

            var model = SphereGridStats.Compute(board, 0);
            type.GetField("_statsModel", Any)!.SetValue(view, model);
            type.GetMethod("RefreshStatsPanelText", Any)!.Invoke(view, new object[] { 0 });
            view.StatsPanelOpen = true;
            view.ToggleStatsTypeForTest("HP");
            view.ToggleStatsTypeForTest("MP");
            view.ToggleStatsTypeForTest("Strength");

            var panel = host.Root.Q<VisualElement>("sphere-stats-panel")!;
            var body = host.Root.Q<VisualElement>("sphere-stats-body")!;

            foreach (bool classic in new[] { false, true })
            {
                sgRoot.EnableInClassList("sg-classic", classic);
                foreach (var (name, w, h) in new[] { ("1280x720", 1280, 720), ("1920x1080", 1920, 1080), ("2974x1338", 2974, 1338) })
                foreach (float scale in new[] { 1.0f, InterfaceScale.Max })
                {
                    string ctx = $"stats {(classic ? "Classic" : "Remastered")} {name}@{Mathf.RoundToInt(scale * 100)}%";
                    host.LayoutAt(w, h, scale, view);

                    Assert.That(panel.resolvedStyle.backgroundColor.a, Is.GreaterThanOrEqualTo(0.97f),
                        $"{ctx}: panel card is see-through over the grid (alpha={panel.resolvedStyle.backgroundColor.a:0.00})");

                    var rows = new List<VisualElement>();
                    // B515 review: body is a ScrollView, rows are descendants of its content container.
                    foreach (var child in body.Query<VisualElement>().ToList())
                        if (child.resolvedStyle.display != DisplayStyle.None &&
                            (child.ClassListContains("sg-stats-row") || child.ClassListContains("sg-stats-subrow")))
                            rows.Add(child);
                    Assert.That(rows.Count, Is.GreaterThanOrEqualTo(24),
                        $"{ctx}: expected all type rows plus expanded sub-rows, got {rows.Count}");

                    float barXMin = 0f, barXMax = 0f, countRight = 0f, extraRight = 0f;
                    bool first = true;
                    Rect prev = default;
                    foreach (var row in rows)
                    {
                        Rect rr = row.worldBound;
                        var label = row.Q<Label>(className: "sg-stats-name") ?? row.Q<Label>(className: "sg-stats-subname");
                        Assert.That(label, Is.Not.Null, $"{ctx}: row has no name label in the fixed label column");
                        Rect lr = label!.worldBound;
                        Assert.That(rr.height, Is.GreaterThanOrEqualTo(lr.height - 0.5f),
                            $"{ctx}: row '{label.text}' is shorter than its text and cuts descenders (row={rr}, label={lr})");
                        Assert.That(lr.yMin, Is.GreaterThanOrEqualTo(rr.yMin - 0.5f), $"{ctx}: '{label.text}' spills above its row ({rr}, {lr})");
                        Assert.That(lr.yMax, Is.LessThanOrEqualTo(rr.yMax + 0.5f), $"{ctx}: '{label.text}' spills below its row ({rr}, {lr})");
                        if (prev.width > 0f)
                            Assert.That(rr.yMin, Is.GreaterThanOrEqualTo(prev.yMax - 0.5f),
                                $"{ctx}: rows overlap ('{label.text}' {rr} starts before previous row ends {prev})");
                        prev = rr;

                        var track = row.Q<VisualElement>(className: "sg-stats-track");
                        var count = row.Q<Label>(className: "sg-stats-count");
                        var extra = row.Q<Label>(className: "sg-stats-extra");
                        Assert.That(track, Is.Not.Null, $"{ctx}: row '{label.text}' has no bar in the shared bar column");
                        Assert.That(count, Is.Not.Null, $"{ctx}: row '{label.text}' (incl. sub-rows) has no count in the shared count column");
                        Assert.That(extra, Is.Not.Null, $"{ctx}: row '{label.text}' has no fixed '+N left' column cell");
                        Rect tr = track!.worldBound;
                        if (first)
                        {
                            barXMin = tr.xMin; barXMax = tr.xMax; countRight = count!.worldBound.xMax; extraRight = extra!.worldBound.xMax;
                            first = false;
                        }
                        else
                        {
                            Assert.That(tr.xMin, Is.EqualTo(barXMin).Within(1.5f),
                                $"{ctx}: bar of '{label.text}' starts at {tr.xMin:0.#}, grid bar column starts at {barXMin:0.#}");
                            Assert.That(tr.xMax, Is.EqualTo(barXMax).Within(1.5f),
                                $"{ctx}: bar of '{label.text}' ends at {tr.xMax:0.#}, grid bar column ends at {barXMax:0.#}");
                            Assert.That(count!.worldBound.xMax, Is.EqualTo(countRight).Within(1.5f),
                                $"{ctx}: count of '{label.text}' right edge {count.worldBound.xMax:0.#} != count column {countRight:0.#}");
                            Assert.That(extra!.worldBound.xMax, Is.EqualTo(extraRight).Within(1.5f),
                                $"{ctx}: '+N left' of '{label.text}' right edge {extra.worldBound.xMax:0.#} != extra column {extraRight:0.#}");
                        }
                    }
                }
            }
        }


        // Lane B540: the owner's "grid stats window and node info window overlap slightly for some heights of the
        // node info" (airship bridge, 2738x1338). The node info strip is the footer (name, help, "Unlocked by" chips,
        // hint line); its height grows with the node's text and with a narrower window, while the Grid Stats panel
        // is docked at the bottom of the dock above it. The dock's bottom now follows the footer's measured height.
        [Test]
        public void StatsPanelNeverOverlapsTheNodeInfoFooterAtAnyFooterHeight()
        {
            using var host = new LayoutHost();
            using var view = new SphereGridView(host.Root);
            var type = typeof(SphereGridView);
            var sgRoot = host.Root.Q<VisualElement>("sphere-grid")!;
            Ui.Show(sgRoot, true);

            var renderFooter = type.GetMethod("RenderFooter", Any)!;
            var syncReserve = type.GetMethod("SyncFooterReserve", Any, null, Type.EmptyTypes, null)!;
            var footer = host.Root.Q<VisualElement>("sphere-title")!;
            var footerHelp = footer.Q<Label>(className: "sg-footer-help")!;
            var stats = host.Root.Q<VisualElement>("sphere-stats-panel")!;
            var dock = host.Root.Q<VisualElement>("sphere-dock-area")!;
            var snap = new Snapshot();

            var cases = new (string Label, int W, int H, float Scale, byte Mask, int ActiveChr, string[] Names, string Lang, string NodeName, string Help)[]
            {
                ("owner-2738x1338-85", 2738, 1338, 0.85f, 0x58, 3, EnglishSeven, "en", "Defense +3", "Raises Defense by 3 points."),
                ("16:9-1920x1080", 1920, 1080, 1.0f, 0x7f, 0, EnglishSeven, "en", "Magic Defense +4", "Raises Magic Defense by 4 points."),
                ("16:9-1280x720", 1280, 720, 1.0f, 0x7f, 6, EnglishSeven, "en", "Strength +4", "Raises Strength by 4 points."),
                ("21:9-2560x1080", 2560, 1080, 1.0f, 0x7f, 2, LongSeven, "en", "Magic Defense +4", "Raises Magic Defense by 4 points."),
                ("4:3-1024x768", 1024, 768, 1.0f, 0x7f, 3, EnglishSeven, "en", "Defense +3", "Raises Defense by 3 points."),
                ("4:3-1024x768-150", 1024, 768, 1.5f, 0x7f, 3, LongSeven, "en", "Magic Defense +4", "Raises Magic Defense by 4 points."),
                ("4:3-1024x768-jp", 1024, 768, 1.0f, 0x7f, 1, JapaneseSeven, "jp", "物理防御＋４", "物理防御が４ポイントアップします。"),
                ("16:9-1920x1080-jp", 1920, 1080, 1.0f, 0x7f, 6, JapaneseSeven, "jp", "オートプロテス", "物理防御を自動で発動する。"),
            };

            var overlappedBefore = new List<string>();
            foreach (var tc in cases)
            {
                BuildTestBoard(view, tc.Mask);
                SetChrNames(view, tc.Names);
                var text = BuildUiText(tc.Lang, tc.NodeName, tc.NodeName);
                type.GetField("_footerCursor", Any)!.SetValue(view, int.MinValue);
                renderFooter.Invoke(view, new object[] { snap, text, tc.ActiveChr, 0, false });
                Ui.Text(footerHelp, tc.Help);
                Ui.Show(footerHelp, true);

                foreach (bool open in new[] { false, true })
                {
                    view.StatsPanelOpen = open;
                    host.LayoutAt(tc.W, tc.H, tc.Scale, view);
                    syncReserve.Invoke(view, null); // what the view's per-frame update does
                    host.LayoutAt(tc.W, tc.H, tc.Scale, view);

                    string ctx = $"{tc.Label} stats {(open ? "open" : "collapsed")}";
                    Rect f = footer.worldBound, s = stats.worldBound, d = dock.worldBound;
                    Assert.That(f.height, Is.GreaterThan(40f), $"{ctx}: footer not laid out ({f})");
                    Assert.That(s.height, Is.GreaterThan(10f), $"{ctx}: stats panel not laid out ({s})");
                    Assert.That(s.yMax, Is.LessThanOrEqualTo(f.yMin - 4f),
                        $"{ctx}: Grid Stats overlaps the node info footer (stats={s}, footer={f})");
                    Assert.That(d.yMax, Is.LessThanOrEqualTo(f.yMin),
                        $"{ctx}: the dock runs into the node info footer (dock={d}, footer={f})");
                    Assert.That(s.yMin, Is.GreaterThanOrEqualTo(d.yMin - 0.5f),
                        $"{ctx}: Grid Stats leaves the dock at the top (stats={s}, dock={d})");

                    // With the stylesheet's fixed 114 px reserve the dock (and the panel docked at its bottom) would
                    // have ended below this footer's top: the case that used to overlap.
                    float fixedDockBottom = host.Root.worldBound.yMax - 114f;
                    if (fixedDockBottom > f.yMin + 1f && !overlappedBefore.Contains(tc.Label))
                        overlappedBefore.Add(tc.Label);
                }
            }
            Assert.That(overlappedBefore, Is.Not.Empty,
                "the census has no footer taller than the fixed 114 px reserve, so it would not have caught the bug");
        }

        // Lane B540: the same disjointness for tall node text in every one of the game's eight text languages.
        [Test]
        public void StatsPanelNeverOverlapsTheNodeInfoFooterForTallTextInEveryLanguage()
        {
            using var host = new LayoutHost();
            using var view = new SphereGridView(host.Root);
            var type = typeof(SphereGridView);
            var sgRoot = host.Root.Q<VisualElement>("sphere-grid")!;
            Ui.Show(sgRoot, true);

            var renderFooter = type.GetMethod("RenderFooter", Any)!;
            var syncReserve = type.GetMethod("SyncFooterReserve", Any, null, Type.EmptyTypes, null)!;
            var footer = host.Root.Q<VisualElement>("sphere-title")!;
            var footerHelp = footer.Q<Label>(className: "sg-footer-help")!;
            var stats = host.Root.Q<VisualElement>("sphere-stats-panel")!;
            var dock = host.Root.Q<VisualElement>("sphere-dock-area")!;
            var snap = new Snapshot();

            var windows = new (int W, int H, float Scale)[]
            {
                (1024, 768, 1.0f), (1920, 1080, 1.0f), (1280, 720, 1.0f), (1024, 768, 1.5f),
            };
            bool fixedReserveWouldOverlap = false;
            foreach (var lang in TallTextByLanguage)
            {
                BuildTestBoard(view, 0x7f);
                SetChrNames(view, lang.Names);
                var text = BuildUiText(lang.Lang, lang.Node, lang.Node);
                type.GetField("_footerCursor", Any)!.SetValue(view, int.MinValue);
                renderFooter.Invoke(view, new object[] { snap, text, 3, 0, false });
                Ui.Text(footerHelp, lang.Help);
                Ui.Show(footerHelp, true);

                foreach (var win in windows)
                {
                    foreach (bool open in new[] { false, true })
                    {
                        view.StatsPanelOpen = open;
                        host.LayoutAt(win.W, win.H, win.Scale, view);
                        syncReserve.Invoke(view, null); // what the view's per-frame update does
                        host.LayoutAt(win.W, win.H, win.Scale, view);

                        string ctx = $"{lang.Lang} {win.W}x{win.H}@{win.Scale} stats {(open ? "open" : "collapsed")}";
                        Rect f = footer.worldBound, s = stats.worldBound, d = dock.worldBound;
                        Assert.That(f.height, Is.GreaterThan(40f), $"{ctx}: footer not laid out ({f})");
                        Assert.That(s.height, Is.GreaterThan(10f), $"{ctx}: stats panel not laid out ({s})");
                        Assert.That(s.yMax, Is.LessThanOrEqualTo(f.yMin - 4f),
                            $"{ctx}: Grid Stats overlaps the node info footer (stats={s}, footer={f})");
                        Assert.That(d.yMax, Is.LessThanOrEqualTo(f.yMin),
                            $"{ctx}: the dock runs into the node info footer (dock={d}, footer={f})");
                        if (host.Root.worldBound.yMax - 114f > f.yMin + 1f) fixedReserveWouldOverlap = true;
                    }
                }
            }
            Assert.That(TallTextByLanguage.Length, Is.EqualTo(8), "the game has eight text languages (jp en fr de it es kr ch)");
            Assert.That(fixedReserveWouldOverlap, Is.True,
                "no footer in the census is taller than the stylesheet's fixed 114 px reserve, so it would not have caught the bug");
        }

    }
}
