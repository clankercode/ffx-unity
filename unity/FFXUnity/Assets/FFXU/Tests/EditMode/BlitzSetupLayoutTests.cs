// FFXU (lane B413, blitz-setup-scorers): the set-up card never covers the game's own Positions/formation lists,
// and a mod section's rows line up with the card's own rows.
using System.IO;
using System.Text.RegularExpressions;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.Blitz;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests
{
    public sealed class BlitzSetupLayoutTests
    {
        /// <summary>The screens the brief names: 16:9, 21:9 and 4:3.</summary>
        private static readonly Vector2Int[] Screens =
        {
            new Vector2Int(1280, 720), new Vector2Int(1680, 720), new Vector2Int(960, 720),
        };

        /// <summary>The Interface scales the brief names (85% - 150%) and the largest the slider offers.</summary>
        private static readonly float[] UiScales = { 0.85f, 1.0f, 1.5f, 1.62f };

        /// <summary>
        /// The card's own sizes in panel units: the smallest it may be, the one measured live at 100%, and the widest
        /// and tallest the stylesheet allows (max-width 420).
        /// </summary>
        private static readonly Vector2[] CardSizes =
        {
            new Vector2(230f, 120f), new Vector2(250f, 230f), new Vector2(395f, 336f), new Vector2(420f, 420f),
        };

        /// <summary>The panel's size in panel units for a screen at an Interface scale.</summary>
        private static Vector2 PanelFor(Vector2Int screen, float uiScale)
        {
            float pxPerPoint = InterfaceScale.Panel(uiScale, screen.x, screen.y)
                * InterfaceScale.PixelsPerUnit(screen.x, screen.y);
            return new Vector2(screen.x / pxPerPoint, screen.y / pxPerPoint);
        }

        [Test]
        public void SetUpCardNeverCoversTheGamesPositionsOrFormationLists()
        {
            foreach (var screen in Screens)
                foreach (var uiScale in UiScales)
                {
                    var panel = PanelFor(screen, uiScale);
                    var frame = MessageView.DesignFrame(panel);
                    // the game's own lists: in the right column of the frame's top band on the Assign Positions page,
                    // in the left column on the Set Mark page
                    var positions = BlitzCards.GamePositionsBand(panel);
                    var setMarkList = BlitzCards.GameSetMarkBand(panel);
                    foreach (var card in CardSizes)
                    {
                        string what = $"{screen.x}x{screen.y} at {uiScale * 100f:F0}% ({card.x:F0}x{card.y:F0})";

                        // a mod-only card (a mod section with no native card, the half-time Assign Positions page):
                        // the game's Positions list is in the right column there
                        var modOnly = BlitzCards.SetupRect(panel, markMode: false, card, standalone: true);
                        Assert.That(modOnly.Overlaps(positions), Is.False,
                            $"{what}: the mod card covers the game's Positions list");
                        Assert.That(modOnly.Overlaps(setMarkList), Is.False,
                            $"{what}: the mod card covers the game's Set Mark list");
                        Assert.That(modOnly.yMin, Is.GreaterThanOrEqualTo(positions.yMax),
                            $"{what}: the mod card must sit under the game's list, not over it");
                        // the card is clamped to the panel, like the native card: on a 21:9 screen a wide card can
                        // reach into the pillarbox beside the 16:9 design frame, where the game draws no list
                        Assert.That(modOnly.xMax, Is.LessThanOrEqualTo(panel.x + 0.01f),
                            $"{what}: the mod card runs off the right of the screen");
                        Assert.That(modOnly.yMax, Is.LessThanOrEqualTo(panel.y + 0.01f),
                            $"{what}: the mod card runs off the bottom of the screen");
                        Assert.That(modOnly.height, Is.LessThanOrEqualTo(BlitzCards.StandaloneFreeHeight(panel) + 0.01f),
                            $"{what}: the mod card must not grow past the free area under the list");

                        // the native Set Mark card: that page's list is in the left column
                        var native = BlitzCards.SetupRect(panel, markMode: false, card);
                        Assert.That(native.Overlaps(setMarkList), Is.False,
                            $"{what}: the Set Mark card covers the game's player list");

                        // the "Mark:" card (bottom right of the frame) is clear of the game's left-hand list; it
                        // grows up and left, so a tall mod section can reach the frame's top band, but that page
                        // (msg 39) draws no Positions/formation list: its right-hand list is the mark opponents
                        var mark = BlitzCards.SetupRect(panel, markMode: true, card);
                        Assert.That(mark.Overlaps(setMarkList), Is.False,
                            $"{what}: the Mark card covers the game's Set Mark list");
                        Assert.That(mark.xMin, Is.GreaterThanOrEqualTo(frame.xMin - 0.01f),
                            $"{what}: the Mark card is outside the frame on the left");
                        Assert.That(mark.yMin, Is.GreaterThanOrEqualTo(frame.yMin - 0.01f),
                            $"{what}: the Mark card is outside the frame at the top");
                    }
                }
        }

        [Test]
        public void TheModOnlyCardStartsUnderTheGamesPositionsList()
        {
            var panel = new Vector2(1600f, 900f);
            var frame = MessageView.DesignFrame(panel);
            var positions = BlitzCards.GamePositionsBand(panel);
            var origin = BlitzCards.SetupOrigin(panel, markMode: false, standalone: true);
            Assert.That(origin.x, Is.EqualTo(frame.x + frame.width * 0.60f).Within(0.01f));
            Assert.That(origin.y, Is.GreaterThanOrEqualTo(positions.yMax),
                "the mod-only card starts under the game's Positions list");
            var box = BlitzCards.SetupRect(panel, markMode: false, new Vector2(250f, 230f), standalone: true);
            Assert.That(box.yMin, Is.EqualTo(origin.y).Within(0.01f));
            Assert.That(box.xMin, Is.EqualTo(origin.x).Within(0.01f));

            // the native Set Mark card keeps its place in the empty right half
            var native = BlitzCards.SetupOrigin(panel, markMode: false);
            Assert.That(native.x, Is.GreaterThanOrEqualTo(frame.x + frame.width * 0.58f));
            Assert.That(native.y, Is.LessThan(frame.y + frame.height * 0.40f));
        }

        [Test]
        public void TheModOnlyCardIsPlacedByItsTopLeftCornerUnderTheList()
        {
            var root = new UnityEngine.UIElements.VisualElement();
            var cards = new BlitzCards(root);
            var at = new Vector2(1600f, 900f);
            cards.Place(at);
            cards.SetStandaloneForTest(true);
            var origin = BlitzCards.SetupOrigin(at, markMode: false, standalone: true);
            Assert.That(cards.SetupBox.style.left.value.value, Is.EqualTo(origin.x).Within(0.01f));
            Assert.That(cards.SetupBox.style.top.value.value, Is.EqualTo(origin.y).Within(0.01f));
            Assert.That(cards.SetupBox.style.right.keyword, Is.EqualTo(UnityEngine.UIElements.StyleKeyword.Auto));
            Assert.That(cards.SetupBox.style.bottom.keyword, Is.EqualTo(UnityEngine.UIElements.StyleKeyword.Auto));
            Assert.That(cards.SetupStandalone, Is.True);
            // the card never grows past the free area under the game's list
            Assert.That(cards.SetupBox.style.maxHeight.value.value,
                Is.EqualTo(BlitzCards.StandaloneFreeHeight(at)).Within(0.01f));

            cards.SetStandaloneForTest(false);
            Assert.That(cards.SetupBox.style.right.keyword, Is.EqualTo(UnityEngine.UIElements.StyleKeyword.Auto));
            Assert.That(cards.SetupBox.style.bottom.keyword, Is.EqualTo(UnityEngine.UIElements.StyleKeyword.Auto));
            Assert.That(cards.SetupBox.style.left.value.value,
                Is.EqualTo(BlitzCards.SetupOrigin(at, markMode: false).x).Within(0.01f));
            Assert.That(cards.SetupStandalone, Is.False);
        }

        [Test]
        public void ModSectionRowsUseTheCardRowsOwnColumnsAndTextSize()
        {
            string uss = File.ReadAllText(
                Path.Combine(Application.dataPath, "FFXU", "Runtime", "UI", "Resources", "ffxu.uss"));

            // the card's own rows: their text size and their padding
            string name = Rule(uss, @"(?<=^|\n)\.blitz-card-name\s*\{");
            string row = Rule(uss, @"(?<=^|\n)\.blitz-card-row\s*\{");
            Assert.That(name, Is.Not.Null, "Missing .blitz-card-name rule in ffxu.uss");
            Assert.That(row, Is.Not.Null, "Missing .blitz-card-row rule in ffxu.uss");
            float ownSize = Px(name, "font-size");

            // a mod section's rows must not sit in a smaller type of their own: they are the card's rows
            string modRow = Rule(uss, @"(?<=^|\n)\.blitz-card-mod-row\s*>\s*Label\s*\{");
            if (modRow != null)
                Assert.That(Px(modRow, "font-size"), Is.GreaterThanOrEqualTo(ownSize),
                    "a mod section's rows must not be smaller than the card's own rows");

            // and they must not set a padding of their own either: .blitz-card-row's padding is the card's
            Assert.That(Rule(uss, @"(?<=^|\n)\.blitz-card-mod-row\s*\{"), Is.Null,
                "a mod row must keep .blitz-card-row's padding");
        }

        private static string Rule(string uss, string selectorPattern)
        {
            var m = Regex.Match(uss, selectorPattern + @"([^}]*)\}");
            return m.Success ? m.Groups[1].Value : null;
        }

        private static float Px(string ruleBody, string property)
        {
            var m = Regex.Match(ruleBody, property + @"\s*:\s*([0-9.]+)px");
            return m.Success ? float.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) : -1f;
        }
    }
}
