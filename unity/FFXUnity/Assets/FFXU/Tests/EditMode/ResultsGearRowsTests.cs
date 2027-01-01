// FFXU (lane B360, results-gear): the battle results' gear rows show each piece's slot dots (the field menu's) and
// its sell value, and hold them at every screen size and interface scale. Made-up names, ids and prices only.
#nullable enable
using System;
using System.Collections.Generic;
using System.Reflection;
using FFXU.Runtime.Allocation;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.Battle;
using FFXU.Runtime.UI.FieldMenu;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;
using FontAsset = UnityEngine.TextCore.Text.FontAsset;

namespace FFXU.Tests
{
    public sealed class ResultsGearRowsTests
    {
        private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        private const char Full = EquipmentModel.SlotFull, Hollow = EquipmentModel.SlotEmpty;

        /// <summary>A native record as <c>ffxu_battle_end_gear</c> writes it, with made-up ids: a weapon for owner 1.</summary>
        private static byte[] Record(byte slots, uint sell, params ushort[] abilities)
        {
            var b = new byte[WonGearCard.RecordBytes];
            b[1] = 0x70;
            b[4] = 1;
            b[9] = slots;
            for (int i = 0; i < 4; i++)
            {
                ushort a = i < abilities.Length ? abilities[i] : (ushort)0xff;
                b[10 + 2 * i] = (byte)a;
                b[11 + 2 * i] = (byte)(a >> 8);
            }
            b[18] = 0xff;
            b[19] = 0xff;
            b[20] = (byte)sell;
            b[21] = (byte)(sell >> 8);
            b[22] = (byte)(sell >> 16);
            b[23] = (byte)(sell >> 24);
            return b;
        }

        [TestCase(0, "0")]
        [TestCase(1250, "1,250")]
        [TestCase(9_999, "9,999")]
        [TestCase(10_000, "10k")]
        [TestCase(10_499, "10k")]
        [TestCase(10_500, "11k")]
        [TestCase(99_999, "100k")]
        [TestCase(123_000, "123k")]
        [TestCase(999_499, "999k")]
        [TestCase(999_500, "1M")]
        [TestCase(999_999, "1M")]
        [TestCase(1_000_000, "1M")]
        [TestCase(1_049_999, "1M")]
        [TestCase(1_050_000, "1.1M")]
        [TestCase(1_150_000, "1.2M")]
        [TestCase(2_345_678, "2.3M")]
        [TestCase(12_345_678, "12.3M")]
        [TestCase(99_999_999, "100M")]
        public void AGilValueIsWholeUnderTenThousandThenThousandsThenMillions(long gil, string shown)
        {
            // whole with digit groups under 10,000; thousands rounded half up from 10,000; millions with one decimal
            // from the value that rounds to a thousand thousands (the ".0" dropped)
            Assert.That(SellValue.Abbreviate(gil), Is.EqualTo(shown));
        }

        [Test]
        public void AnAbbreviatedValueIsNeverWiderThanAWholeOne()
        {
            // a row has room for "9,999" and no more: every larger value is that wide or narrower
            for (long gil = 0; gil < 20_000; gil++) Check(gil);
            // then both sides of every place the text changes: each half thousand, and from a million each half tenth
            for (long gil = 20_500; gil < 1_200_000; gil += 1_000) { Check(gil - 1); Check(gil); }
            for (long gil = 950_000; gil < 1_000_000_000; gil += 100_000) { Check(gil - 1); Check(gil); }
            for (long gil = 20_000; gil < 3_000_000; gil += 97) Check(gil); // and values between them
            Check(-5);

            static void Check(long gil)
            {
                string shown = SellValue.Abbreviate(gil);
                if (shown.Length > 6 || shown.Contains(".0M", StringComparison.Ordinal)) Assert.Fail($"{gil} shows as '{shown}'");
            }
        }

        [Test]
        public void EveryPieceOfZeroToFourSlotsAndZeroToFourAbilitiesHasItsDots()
        {
            for (int slots = 0; slots <= 4; slots++)
                for (int abilities = 0; abilities <= 4; abilities++)
                {
                    var ids = new ushort[abilities];
                    for (int i = 0; i < abilities; i++) ids[i] = (ushort)(0x8001 + i);
                    var r = WonGearCard.Read(Record((byte)slots, 125, ids), 0);
                    int count = Math.Max(slots, abilities);      // an ability past the slot count still has its slot
                    int filled = Math.Min(abilities, count);
                    string want = new string(Full, filled) + new string(Hollow, count - filled);
                    string where = $"slots {slots}, abilities {abilities}";
                    Assert.That(WonGearCard.SlotCount(in r), Is.EqualTo(count), where);
                    Assert.That(WonGearCard.FilledAbilities(in r), Is.EqualTo(abilities), where);
                    Assert.That(WonGearCard.SlotDots(in r), Is.EqualTo(want), where);
                    Assert.That(want, Is.EqualTo(EquipmentModel.SlotDots(count, filled)), "the field menu's own dots");
                }
            var none = WonGearCard.Read(Record(0, 0), 0);
            Assert.That(WonGearCard.SlotDots(in none), Is.Empty, "a piece without slots");
        }

        [Test]
        public void GapsAndCountsPastFourGiveTheFieldMenusDots()
        {
            // the ability in the second place, after an empty one
            string Dots(byte slots, int at)
            {
                var r = WonGearCard.Read(Record(slots, 0, 0xff, (ushort)(0x8000 | at)), 0);
                return WonGearCard.SlotDots(in r);
            }

            // one ability in the second place: two slots, the record's, shown filled first as the field menu does
            Assert.That(Dots(0, 5), Is.EqualTo($"{Full}{Hollow}"));
            Assert.That(Dots(2, 5), Is.EqualTo($"{Full}{Hollow}"));
            Assert.That(Dots(7, 5), Is.EqualTo($"{Full}{Hollow}{Hollow}{Hollow}"), "a slot count past four shows four");
            Assert.That(EquipmentModel.SlotDots(3, 5), Is.EqualTo($"{Full}{Full}{Full}"), "more abilities than slots: all filled");
            Assert.That(EquipmentModel.SlotDots(-1, 2), Is.Empty);
        }

        [Test]
        public void TheRecordCarriesTheSellPriceAndSaysItAsTheShopDoes()
        {
            const uint unknown = 0xffff_ffff;
            Assert.That(WonGearCard.SellUnknown, Is.EqualTo(unknown));
            var b = Record(2, 0x0123_4567, 0x8001, 0xff);
            var r = WonGearCard.Read(b, 0);
            Assert.That(r.Sell, Is.EqualTo(0x0123_4567), "the last four bytes, little-endian");
            Assert.That(r.SellKnown, Is.True);
            Assert.That(r.Slots, Is.EqualTo(2), "the price does not move the other fields");
            Assert.That(r.Ability1, Is.EqualTo(0xff));

            Assert.That(SellValue.Abbreviate(1_250) + SellValue.Unit, Is.EqualTo("1,250 G"), "the shop's list writes a price so");
            Assert.That(SellValue.Abbreviate(12_500), Is.EqualTo("13k"), "10,000 and up: thousands, rounded half up");
            foreach (var (sell, shown) in new[]
            {
                (125u, "125 G"), (9_999u, "9,999 G"), (123_000u, "123k G"), (1_150_000u, "1.2M G"),
                (0u, ""), (unknown, ""),
            })
            {
                var rec = WonGearCard.Read(Record(1, sell), 0);
                Assert.That(SellValue.RowText(in rec), Is.EqualTo(shown), sell == unknown ? "unknown" : sell.ToString());
            }

            var fresh = WonGearCard.Read(new byte[WonGearCard.RecordBytes], 0);
            Assert.That(fresh.SellKnown, Is.True, "a record without the price word is a piece that cannot be sold");
            Assert.That(SellValue.CardText(in fresh), Is.EqualTo("Cannot be sold"));
            Assert.That(SellValue.CardText(in r), Is.EqualTo("Sells for 19,088,743 G"));
            var none = WonGearCard.Read(Record(1, unknown), 0);
            Assert.That(SellValue.CardText(in none), Is.Empty, "nothing is said about a price the game has not loaded");

            var other = r;
            Assert.That(WonGearCard.Same(in r, in other), Is.True);
            other.Sell = 125;
            Assert.That(WonGearCard.Same(in r, in other), Is.False, "a price that arrives later is a change");
        }

        /// <summary>
        /// An editor panel with the game's theme, the sheets named, and the game font, laid out on demand (the approach
        /// of <c>SensorOverkillLayoutTests</c>, lane B319).
        /// </summary>
        private sealed class Sheets : IDisposable
        {
            private readonly ScriptableObject _owner;
            private readonly object _panel;
            private readonly object _updater;
            private readonly MethodInfo _updatePhase;
            private readonly object _phaseStyles, _phaseLayout, _phaseTransform;
            private readonly FontAsset? _font;

            internal readonly VisualElement Root;

            /// <summary>The game's font as <c>Ui.InstallFonts</c> loads it (null where the editor has none).</summary>
            internal static Font? GameFont { get; } = Resources.Load<Font>("Lato-Regular");
            internal static bool FontLoaded => GameFont != null;

            internal Sheets(int width, int height, params string[] names)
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
                foreach (string name in names)
                {
                    var sheet = Resources.Load<StyleSheet>(name);
                    Assert.That(sheet, Is.Not.Null, name + " is a resource");
                    Root.styleSheets.Add(sheet!);
                }
                var font = GameFont;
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
                TextCoreTestFonts.Destroy(_font);
                UnityEngine.Object.DestroyImmediate(_owner);
            }
        }

        private static VisualElement Column(VisualElement parent, string title)
        {
            var column = new VisualElement { pickingMode = PickingMode.Ignore };
            column.AddToClassList("br-col");
            column.AddToClassList("br-section");
            Ui.Label(column, "br-col-title", title);
            parent.Add(column);
            return column;
        }

        /// <summary>
        /// The results screen's panel and spoils as <c>BattleEndView</c> builds them (its root, the panel, the spoils
        /// with the other columns and "Equipment won" with the gear list), and the gear rows' parts.
        /// </summary>
        private sealed class Spoils : IDisposable
        {
            private readonly Sheets _sheets;
            internal readonly MenuList List;
            internal readonly GearRowParts Parts;
            internal readonly VisualElement GearBox;
            internal readonly bool Exchange;

            internal Spoils(int width, int height, bool exchange)
            {
                Exchange = exchange;
                _sheets = new Sheets(width, height, "ffxu", "ffxu-battle-results");
                var root = new VisualElement { name = "battle-results", pickingMode = PickingMode.Ignore };
                root.AddToClassList("br-root");
                root.style.position = Position.Absolute;
                root.style.left = root.style.top = root.style.right = root.style.bottom = 0;
                root.style.alignItems = Align.Center;
                root.style.justifyContent = Justify.Center;
                root.style.paddingLeft = root.style.paddingRight = 24;
                root.style.paddingTop = root.style.paddingBottom = 24;
                _sheets.Root.Add(root);
                var panel = Ui.Panel(root, "battle-end");
                panel.AddToClassList("br-panel");
                panel.EnableInClassList("br-exchange", exchange);
                var spoils = new VisualElement { pickingMode = PickingMode.Ignore };
                spoils.AddToClassList("br-spoils");
                panel.Add(spoils);
                var left = new VisualElement { pickingMode = PickingMode.Ignore };
                left.AddToClassList("br-spoils-left");
                spoils.Add(left);
                if (exchange) Column(left, "Equipment held").AddToClassList("br-col-held");
                else
                {
                    var normal = new VisualElement { pickingMode = PickingMode.Ignore };
                    normal.AddToClassList("br-spoils-normal");
                    left.Add(normal);
                    Column(normal, "Gil");
                    Column(normal, "Items");
                }
                var gearColumn = Column(spoils, "Equipment won");
                gearColumn.AddToClassList(BattleEndView.GearColumnClass);
                GearBox = new VisualElement { pickingMode = PickingMode.Ignore };
                GearBox.AddToClassList("br-gear-box");
                gearColumn.Add(GearBox);
                List = new MenuList(GearBox, "spoils-gear", false);
                Parts = new GearRowParts(List);
            }

            /// <summary>Shows the rows, then settles their lines and heights as the view's Tick does.</summary>
            internal void Show(string[] names, string[] dots, string[] values, string[] owners, bool tight)
            {
                List.Present(names, -1, 0, null, null, owners, null);
                ApplyHeights(tight);
                Parts.Sync(dots, values);
                for (int pass = 0; pass < 4; pass++)
                {
                    _sheets.Layout();
                    if (!Parts.RefreshLayout()) break;
                    ApplyHeights(tight);
                }
                _sheets.Layout();
            }

            private void ApplyHeights(bool tight)
            {
                float rowH = BattleEndView.GearRowHeightOf(Parts, Exchange, tight);
                List.RowHeight = rowH;
                GearBox.style.height = List.ShownRows * rowH;
            }

            public void Dispose() => _sheets.Dispose();
        }

        private static readonly string[] Names =
        {
            "Longsword of the North", "Short Blade", "Bracer", "Shield of the Coast", "Ring", "Second Long Blade Name",
        };
        private static readonly string[] Dots = { "●●●○", "●●○○", "○○○○", "", "●", "●●●●" };
        private static readonly string[] Values = { "9,999 G", "123k G", "", "1.2M G", "10k G", "" };
        private static readonly string[] Owners = { "for Tim", "", "for Kim", "for Luna", "for Aaron", "for Rick" };

        private static TestCaseData Screen(int width, int height, string where) =>
            new TestCaseData((width, height, where)).SetName($"GearRowsHoldNameDotsValueAndOwnerAtEverySizeAndScale({where})");

        public static readonly TestCaseData[] Screens =
        {
            Screen(1280, 720, "1280x720 at 100%"),
            Screen(1920, 1080, "1920x1080 at 100%"),
            Screen(1680, 720, "21:9 at 100%"),
            Screen(2560, 1080, "2560x1080 at 100%"),
            Screen((int)(1280 / InterfaceScale.MaxPanelScale), (int)(720 / InterfaceScale.MaxPanelScale), "1280x720 at the largest scale"),
            Screen((int)(1920 / InterfaceScale.Max), (int)(1080 / InterfaceScale.Max), "1920x1080 at the largest scale"),
            Screen((int)(1680 / InterfaceScale.MaxPanelScale), (int)(720 / InterfaceScale.MaxPanelScale), "21:9 at the largest scale"),
        };

        [TestCaseSource(nameof(Screens))]
        public void GearRowsHoldNameDotsValueAndOwnerAtEverySizeAndScale((int width, int height, string where) screen)
        {
            foreach (bool exchange in new[] { false, true })
                foreach (bool tight in new[] { false, true })
                {
                    using var spoils = new Spoils(screen.width, screen.height, exchange);
                    spoils.Show(Names, Dots, Values, Owners, tight);
                    float rowH = BattleEndView.GearRowHeightOf(spoils.Parts, exchange, tight);
                    string context = $"{screen.where}, {(exchange ? "exchange" : "results")}{(tight ? ", tight" : "")}";
                    for (int i = 0; i < Names.Length; i++)
                    {
                        var row = spoils.List.RowElement(i);
                        Assert.That(row, Is.Not.Null, context);
                        AssertRowHoldsItsParts(spoils, i, rowH, context);
                    }
                    Assert.That(spoils.GearBox.layout.height, Is.EqualTo(Names.Length * rowH).Within(0.5f), context + ": the box holds the rows");
                }
        }

        private static void AssertRowHoldsItsParts(Spoils spoils, int i, float rowH, string context)
        {
            var row = spoils.List.RowElement(i);
            string where = $"{context}: row {i} '{Names[i]}'";
            var rs = row.resolvedStyle;
            var box = row.worldBound;
            var inner = Rect.MinMaxRect(box.xMin + rs.paddingLeft + rs.borderLeftWidth, box.yMin + rs.paddingTop + rs.borderTopWidth,
                box.xMax - rs.paddingRight - rs.borderRightWidth, box.yMax - rs.paddingBottom - rs.borderBottomWidth);
            Assert.That(row.worldBound.height, Is.EqualTo(rowH).Within(0.5f), where + ": every row is the height the view gave the list");

            var name = spoils.List.RowTextElement(i);
            var probe = row.Q<Label>(className: GearRowParts.ProbeClass);
            var dots = row.Q<Label>(className: GearRowParts.DotsClass);
            var value = row.Q<Label>(className: GearRowParts.ValueClass);
            var owner = row.Q<Label>(className: "ui-count");
            Assert.That((probe.text, dots.text, value.text, owner?.text ?? ""), Is.EqualTo((Names[i], Dots[i], Values[i], Owners[i])), where);
            bool hasDots = Dots[i].Length > 0, hasValue = Values[i].Length > 0, hasOwner = Owners[i].Length > 0;
            Assert.That(Shown(dots), Is.EqualTo(hasDots), where + ": the dots show when the piece has slots");
            Assert.That(Shown(value), Is.EqualTo(hasValue), where + ": the value shows when the price is known");
            Assert.That(Shown(owner), Is.EqualTo(hasOwner), where);
            Assert.That(probe.resolvedStyle.visibility, Is.EqualTo(Visibility.Hidden), where + ": the name's twin is never seen");

            // nothing shown leaves the row's content box (the dots and the value sit in the row's facts box)
            var shown = new List<VisualElement>();
            foreach (var child in row.Children()) if (child.ClassListContains(GearRowParts.FactsClass)) shown.AddRange(child.Children());
                else shown.Add(child);
            foreach (var child in shown)
            {
                if (child == probe || !Shown(child)) continue;
                var b = child.worldBound;
                string part = $"{where}: {string.Join(" ", child.GetClasses())} {b}";
                Assert.That(b.xMin, Is.GreaterThanOrEqualTo(inner.xMin - 0.5f), () => part + " starts inside " + inner + Boxes(spoils, row));
                Assert.That(b.xMax, Is.LessThanOrEqualTo(inner.xMax + 0.5f), () => part + " ends inside " + inner + Boxes(spoils, row));
                Assert.That(b.yMin, Is.GreaterThanOrEqualTo(inner.yMin - 0.5f), () => part + " starts inside " + inner + Boxes(spoils, row));
                Assert.That(b.yMax, Is.LessThanOrEqualTo(inner.yMax + 0.5f), () => part + " ends inside " + inner + Boxes(spoils, row));
            }

            // the name is whole whenever it fits: on one line it is never shrunk; on two its line holds the name and
            // the owner only, the room the name had before the dots and the value came
            bool twoLine = spoils.Parts.IsTwoLine(i);
            float line = twoLine ? inner.xMax - name!.worldBound.xMin - (hasOwner ? owner!.worldBound.width + GearRowParts.OwnerGap : 0f) : float.MaxValue;
            Assert.That(name!.layout.width, Is.GreaterThanOrEqualTo(Math.Min(probe.layout.width, line) - 0.5f), where + ": the name is cut though it would fit");

            // the dots follow the name on one line and sit under it on two; the value is right of the dots on both
            if (hasDots)
            {
                if (twoLine) Assert.That(dots.worldBound.yMin, Is.GreaterThanOrEqualTo(name.worldBound.yMax - 0.5f), where + ": dots under the name");
                else Assert.That(dots.worldBound.xMin, Is.GreaterThanOrEqualTo(name.worldBound.xMax - 0.5f), where + ": dots after the name");
                if (hasValue)
                    Assert.That(value.worldBound.xMin, Is.GreaterThanOrEqualTo(dots.worldBound.xMax - 0.5f), where + ": value right of the dots");
            }
            else if (!hasValue)
                Assert.That(twoLine, Is.False, where + ": nothing to put on a second line");
        }

        /// <summary>The row and its children with their boxes, in their parents and in the panel, for a failing assert.</summary>
        private static string Boxes(Spoils spoils, VisualElement row)
        {
            var sb = new System.Text.StringBuilder("\n");
            for (VisualElement? e = row; e != null && e != spoils.GearBox; e = e.parent)
                sb.Append(' ').Append(string.Join(".", e.GetClasses())).Append(" panel ").Append(e.worldBound).Append(" parent ")
                    .Append(e.layout).Append('\n');
            foreach (var child in row.Query<VisualElement>().ToList())
                sb.Append("    ").Append(string.Join(".", child.GetClasses())).Append(" panel ").Append(child.worldBound).Append(" row ")
                    .Append(child.layout).Append(' ').Append(child.resolvedStyle.display).Append('\n');
            return sb.ToString();
        }

        private static bool Shown(VisualElement? e) => e != null && e.resolvedStyle.display != DisplayStyle.None;

        [Test]
        public void ARowThatFitsKeepsOneLineAndOneThatDoesNotRunsOnTwo()
        {
            Assume.That(Sheets.FontLoaded, "the game font, for the widths the player sees");
            // wide: a short name, four slots and a value fit next to each other, so the rows keep their height
            using (var wide = new Spoils(1920, 1080, false))
            {
                wide.Show(Names, Dots, Values, Owners, false);
                Assert.That(wide.Parts.IsTwoLine(1), Is.False, "'Short Blade' with its dots and value fits on one line");
                Assert.That(wide.Parts.AnyTwoLine, Is.True, "the long names with an owner do not");
                Assert.That(wide.List.RowHeightForTest(1), Is.EqualTo(GearRowParts.TwoLineRowH).Within(0.01f), "all the rows share one height");
            }
            // narrow: the same row needs two lines
            using (var narrow = new Spoils((int)(1280 / InterfaceScale.MaxPanelScale), (int)(720 / InterfaceScale.MaxPanelScale), false))
            {
                narrow.Show(Names, Dots, Values, Owners, false);
                Assert.That(narrow.Parts.IsTwoLine(0), Is.True, "at the largest scale 1280x720 gives a long name too little room");
                Assert.That(narrow.Parts.IsTwoLine(1), Is.False, "a short name still fits there");
            }
            // dots alone, or nothing but a name, keep one line even there
            using (var plain = new Spoils((int)(1280 / InterfaceScale.MaxPanelScale), (int)(720 / InterfaceScale.MaxPanelScale), false))
            {
                plain.Show(new[] { "Short Blade", "Bracer" }, new[] { "●●○○", "" }, new[] { "", "" }, new[] { "", "" }, false);
                Assert.That(plain.Parts.AnyTwoLine, Is.False);
                Assert.That(BattleEndView.GearRowHeightOf(plain.Parts, false, false), Is.EqualTo(36f));
                Assert.That(BattleEndView.GearRowHeightOf(plain.Parts, true, true), Is.EqualTo(32f), "the exchange's tight rows");
            }
        }

        [Test]
        public void TheResultsRowsDrawTheFieldMenusDots()
        {
            // the field menu's equipment list: its sheet and a row's dots, as EquipmentPage lays them out
            using (var field = new Sheets(1280, 720, "ffxu", "ffxu-equipment"))
            {
                var fieldDots = Ui.Label(field.Root, GearRowParts.DotsClass, "●●○○");
                field.Layout();
                using var results = new Spoils(1920, 1080, false);
                results.Show(new[] { "Short Blade" }, new[] { "●●○○" }, new[] { "" }, new[] { "" }, false);
                var rowDots = results.List.RowElement(0).Q<Label>(className: GearRowParts.DotsClass)!;
                var a = fieldDots.resolvedStyle;
                var b = rowDots.resolvedStyle;
                Assert.That(b.fontSize, Is.EqualTo(a.fontSize), "size");
                Assert.That(b.letterSpacing, Is.EqualTo(a.letterSpacing), "spacing");
                Assert.That(b.color, Is.EqualTo(a.color), "colour");
                Assert.That((b.paddingLeft, b.paddingRight, b.paddingTop, b.paddingBottom),
                    Is.EqualTo((a.paddingLeft, a.paddingRight, a.paddingTop, a.paddingBottom)), "padding");
                Assert.That(b.marginRight, Is.EqualTo(a.marginRight), "room after the dots");
                Assert.That(rowDots.text, Is.EqualTo($"{Full}{Full}{Hollow}{Hollow}"), "the field menu's glyphs");
            }
        }

        [Test]
        public void ShrinkingOrResettingRowsClearsTwoLineHeightAndAvoidsEmptySecondLines()
        {
            Assume.That(Sheets.FontLoaded, "the game font, for the widths the player sees");
            int narrowW = (int)(1280 / InterfaceScale.MaxPanelScale);
            int narrowH = (int)(720 / InterfaceScale.MaxPanelScale);

            // (a) Row 0 fits on one line, row 1 needs two -> AnyTwoLine is true. When the list shrinks to row 0 only,
            // RefreshLayout must detect AnyTwoLine turning false even though row 0 itself stayed one-line.
            using (var spoils = new Spoils(narrowW, narrowH, false))
            {
                spoils.Show(
                    new[] { "Short Blade", "Longsword of the North" },
                    new[] { "●●○○", "●●●●" },
                    new[] { "10k G", "9,999 G" },
                    new[] { "", "for Aaron" },
                    false);
                Assert.That(spoils.Parts.IsTwoLine(0), Is.False, "row 0 stays on one line");
                Assert.That(spoils.Parts.IsTwoLine(1), Is.True, "row 1 needs two lines");
                Assert.That(spoils.Parts.AnyTwoLine, Is.True);

                spoils.Show(
                    new[] { "Short Blade" },
                    new[] { "●●○○" },
                    new[] { "10k G" },
                    new[] { "" },
                    false);
                Assert.That(spoils.Parts.AnyTwoLine, Is.False, "shrinking past the two-line row clears AnyTwoLine");
                Assert.That(BattleEndView.GearRowHeightOf(spoils.Parts, false, false), Is.EqualTo(36f));
            }

            // (b) A long name + owner with neither dots nor value has nothing to place on a second line.
            using (var noFacts = new Spoils(narrowW, narrowH, false))
            {
                noFacts.Show(
                    new[] { "Longsword of the Distant Northern Coast" },
                    new[] { "" },
                    new[] { "" },
                    new[] { "for Aaron" },
                    false);
                Assert.That(noFacts.Parts.IsTwoLine(0), Is.False, "no empty second line when there are no dots or value");
                Assert.That(noFacts.Parts.AnyTwoLine, Is.False);
            }

            // (c) Reset clears AnyTwoLine and per-row two-line state between opens.
            using (var resettable = new Spoils(narrowW, narrowH, false))
            {
                resettable.Show(Names, Dots, Values, Owners, false);
                Assert.That(resettable.Parts.AnyTwoLine, Is.True);
                resettable.Parts.Reset();
                Assert.That(resettable.Parts.AnyTwoLine, Is.False, "Reset clears AnyTwoLine");
                Assert.That(resettable.Parts.IsTwoLine(0), Is.False, "Reset clears per-row two-line class");
            }
        }

        [Test]
        public void RefreshLayoutAllocatesZeroBytesPerFrameEvenWithoutOwners()
        {
            Assert.That(AllocCounter.Available, Is.True, "editor allocation counter must be active");
            using var spoils = new Spoils(1920, 1080, false);
            // Row 1 has an empty owner string so MenuList does not lazily allocate a ui-count Label for it.
            spoils.Show(Names, Dots, Values, Owners, false);
            spoils.Parts.RefreshLayout(); // warm up once

            long delta = Allocations.LeastBytes(() =>
            {
                long before = AllocCounter.TotalBytes();
                for (int frame = 0; frame < 60; frame++)
                    spoils.Parts.RefreshLayout();
                return AllocCounter.Since(before);
            });
            Assert.That(delta, Is.EqualTo(0L), "steady-state RefreshLayout must allocate zero bytes per frame");
        }
    }
}
