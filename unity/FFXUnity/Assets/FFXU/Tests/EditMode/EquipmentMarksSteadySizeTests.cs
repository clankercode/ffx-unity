#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using FFXU.Api;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.FieldMenu;
using FFXU.Runtime.UI.Shop;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TextCore.Text;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    /// <summary>
    /// Lane B391 (equip-marks): proves that FieldMenu pages (Equipment, Items, Abilities, Status, Overdrive, Aeons,
    /// Customize) and Shop keep one steady panel size when switching between tabs, slots, members, or list lengths.
    /// Written first so it fails against the pre-fix content-sized panels before the steady-size fix is applied.
    /// </summary>
    public sealed class EquipmentMarksSteadySizeTests
    {
        private sealed class PanelHarness : IDisposable
        {
            private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
            private readonly ScriptableObject _owner;
            private readonly object _panel;
            private readonly object _updater;
            private readonly MethodInfo _updatePhase;
            private readonly object _phaseStyles, _phaseLayout, _phaseTransform;
            private readonly FontAsset? _font;
            internal readonly VisualElement Root;
            /// <summary>Lane B435: what the panel lays out at (pixels per point); an editor panel may keep 1.</summary>
            internal readonly float PanelScale;

            internal PanelHarness(int width, int height, float scale = 1f)
            {
                var settings = ScriptableObject.CreateInstance<PanelSettings>();
                // lane B435: the player's panel scale (pixels per unit), at which layout rounds to whole pixels
                settings.scale = scale;
                _owner = settings;
                var uiAsm = typeof(VisualElement).Assembly;
                var panelType = uiAsm.GetType("UnityEngine.UIElements.Panel")!;
                var create = panelType.GetMethod("CreateEditorPanel", Any, null, new[] { typeof(ScriptableObject) }, null)!;
                _panel = create.Invoke(null, new object[] { _owner })!;
                var panelAsm = _panel.GetType();
                PanelScale = panelAsm.GetProperty("scaledPixelsPerPoint", Any)?.GetValue(_panel) is float p ? p : 1f;
                var phaseType = uiAsm.GetType("UnityEngine.UIElements.VisualTreeUpdatePhase")!;
                _updater = panelAsm.GetField("m_VisualTreeUpdater", Any)!.GetValue(_panel)!;
                _updatePhase = _updater.GetType().GetMethod("UpdateVisualTreePhase", Any, null, new[] { phaseType }, null)!;
                _phaseStyles = Enum.Parse(phaseType, "Styles");
                _phaseLayout = Enum.Parse(phaseType, "Layout");
                _phaseTransform = Enum.Parse(phaseType, "TransformClip");

                Root = (VisualElement)panelAsm.GetProperty("visualTree", Any)!.GetValue(_panel)!;
                Root.AddToClassList("ui-game");
                Root.style.width = width;
                Root.style.height = height;
                var theme = Resources.Load<ThemeStyleSheet>("GameUiTheme");
                if (theme != null) Root.styleSheets.Add(theme);
                var ffxu = Resources.Load<StyleSheet>("ffxu");
                if (ffxu != null) Root.styleSheets.Add(ffxu);
                var ttf = Resources.Load<Font>("Lato-Regular");
                if (ttf != null)
                {
                    _font = FontAsset.CreateFontAsset(ttf);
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
                if (_panel is IDisposable d) d.Dispose();
                TextCoreTestFonts.Destroy(_font);
                UnityEngine.Object.DestroyImmediate(_owner);
            }
        }

        private sealed class FakeEquipText : IEquipmentTextResolver
        {
            public string Kernel(int id) => $"Ability {id:x4}";
            public string GearName(long record) => $"Gear {record}";
            public string Member(int index) => index switch { 0 => "Tidus", 1 => "Yuna", 2 => "Auron", _ => $"M{index}" };
            public string Raw(byte[] bytes) => Encoding.UTF8.GetString(bytes);
        }

        private sealed class FakeShopText : IShopTextResolver
        {
            public string Kernel(int id) => $"Item {id:x4}";
            public string KernelHelp(int id) => $"Help {id:x4}";
            public string GearName(long record) => $"Gear {record}";
            public string Member(int index) => index switch { 0 => "Tidus", 1 => "Yuna", 2 => "Auron", _ => $"M{index}" };
            public string Raw(byte[] bytes) => Encoding.UTF8.GetString(bytes);
        }

        private static EquipmentGear MakeGear(ushort slotId, uint nameRec, bool armor, byte slots, byte equippedBy,
            ushort a0 = 0xff, ushort a1 = 0xff, ushort a2 = 0xff, ushort a3 = 0xff, bool unequip = false)
        {
            byte flags = EquipmentGear.FlagValid;
            if (armor) flags |= EquipmentGear.FlagIsArmor;
            if (unequip) flags |= EquipmentGear.FlagUnequip;
            if (!unequip && equippedBy == 0) flags |= EquipmentGear.FlagEquippedByCurrent;
            return new EquipmentGear
            {
                SlotId = slotId,
                EntryFlags = flags,
                GearNameRec = nameRec,
                OwnerChr = 0,
                EquippedBy = equippedBy,
                Formula = armor ? (byte)0 : (byte)1,
                Power = armor ? (byte)0 : (byte)16,
                Crit = armor ? (byte)0 : (byte)3,
                Slots = slots,
                Ability0 = a0,
                Ability1 = a1,
                Ability2 = a2,
                Ability3 = a3,
                PreviewMaxHp = 5920,
                PreviewMaxMp = 412,
            };
        }

        private static EquipmentState MakeEquipState(byte altMode, bool listOpen, int entryCount, short cursor, short first, byte wornSlots)
        {
            var s = new EquipmentState
            {
                Flags = (ushort)(EquipmentState.FlagOpen | EquipmentState.FlagInputReady
                    | (listOpen ? EquipmentState.FlagListOpen : EquipmentState.FlagCanSwitchMember)),
                Update = 1,
                CtrlState = listOpen ? 19u : 10u,
                CurrentPlayer = 0,
                PlayerPos = 0,
                PlayerCount = 3,
                AltMode = altMode,
                ListCursor = listOpen ? cursor : (short)-1,
                ListFirst = first,
                ListVisible = 5,
                EquipUsed = 123,
                EquipMax = 200,
                WeaponCount = 9,
                ArmourCount = 4,
                Hp = 5920,
                MaxHp = 5920,
                Mp = 412,
                MaxMp = 412,
                WornWeapon = MakeGear(0x5000, 100, false, wornSlots, 0, 0x8001, 0x8002, 0x8003, 0x8004),
                WornArmour = MakeGear(0x5010, 200, true, 1, 0, 0x8005),
                Help = Encoding.UTF8.GetBytes("Change equipment."),
            };
            s.Players[0] = 0; s.Players[1] = 1; s.Players[2] = 2;
            for (int i = 0; i < entryCount; i++)
            {
                bool isUnequip = altMode == 1 && i == entryCount - 1;
                s.Entries.Add(MakeGear(
                    isUnequip ? (ushort)0xffff : (ushort)(0x5000 + altMode * 16 + i),
                    isUnequip ? 0u : (uint)(100 + altMode * 100 + i),
                    altMode == 1,
                    isUnequip ? (byte)0 : (byte)((i % 4) + 1),
                    i == 0 ? (byte)0 : (byte)0xff,
                    0x8001, i % 2 == 0 ? (ushort)0x8002 : (ushort)0xff, 0xff, 0xff,
                    unequip: isUnequip));
            }
            s.ListCount = (ushort)s.Entries.Count;
            return s;
        }

        [TestCase(1920, 1080)]
        [TestCase(2560, 1080)]
        [TestCase(1280, 720)]
        public void EquipmentPageKeepsOneSteadyHeightAcrossWeaponArmourAndCompare(int width, int height)
        {
            using var harness = new PanelHarness(width, height);
            using var page = new EquipmentPage(harness.Root, null);
            var text = new FakeEquipText();

            // Weapon list open with 9 items scrolled down (compare + ▲ more above visible), like owner report 1719.
            page.RenderStagedForTest(MakeEquipState(altMode: 0, listOpen: true, entryCount: 9, cursor: 7, first: 2, wornSlots: 4), text, classic: false);
            harness.Layout();
            var weaponOpen = page.PanelBounds;
            var armourCardOnWeapon = page.SlotElement(1).worldBound;

            // Armour slot-select with 4 items + unequip (no compare, no ▲ more), like owner report 1721.
            page.RenderStagedForTest(MakeEquipState(altMode: 1, listOpen: false, entryCount: 5, cursor: -1, first: 0, wornSlots: 1), text, classic: false);
            harness.Layout();
            var armourClosed = page.PanelBounds;
            var armourCardOnArmour = page.SlotElement(1).worldBound;

            // Armour list open with 1 item.
            page.RenderStagedForTest(MakeEquipState(altMode: 1, listOpen: true, entryCount: 2, cursor: 0, first: 0, wornSlots: 1), text, classic: false);
            harness.Layout();
            var armourOpen = page.PanelBounds;

            Assert.That(weaponOpen.height, Is.GreaterThan(400f), "panel laid out");
            Assert.That(armourClosed.height, Is.EqualTo(weaponOpen.height).Within(0.5f),
                $"Equipment panel height jumped between Weapon list-open ({weaponOpen.height:F1}) and Armour slot-select ({armourClosed.height:F1}) at {width}x{height}");
            Assert.That(armourOpen.height, Is.EqualTo(weaponOpen.height).Within(0.5f),
                $"Equipment panel height jumped between Weapon list-open ({weaponOpen.height:F1}) and Armour list-open ({armourOpen.height:F1}) at {width}x{height}");
            Assert.That(armourClosed.yMin, Is.EqualTo(weaponOpen.yMin).Within(0.5f),
                $"Equipment panel top shifted ({weaponOpen.yMin:F1} -> {armourClosed.yMin:F1}) at {width}x{height}");
            Assert.That(armourCardOnArmour.yMin, Is.EqualTo(armourCardOnWeapon.yMin).Within(0.5f),
                $"Armour slot card shifted vertically ({armourCardOnWeapon.yMin:F1} -> {armourCardOnArmour.yMin:F1}) when Weapon slot abilities changed");
        }

        [Test]
        public void ShopPanelKeepsOneSteadyHeightBetweenShortBuyAndLongSellLists()
        {
            using var harness = new PanelHarness(1920, 1080);
            var view = new ShopView(harness.Root, null);
            var text = new FakeShopText();

            var buyState = new ShopState
            {
                Flags = ShopState.FlagOpen | ShopState.FlagWeaponShop | ShopState.FlagReady | ShopState.FlagInputReady | ShopState.FlagFreeEquipSlot,
                Page = ShopPage.BuyList,
                ActiveTab = 0,
                ListCursor = 0,
                ListVisible = 9,
                Gil = 5000,
                EquipUsed = 12,
                EquipMax = 200,
            };
            for (int i = 0; i < 2; i++)
                buyState.Buy.Add(new ShopEntry { Id = (ushort)(10 + i), Flags = ShopEntry.FlagIsGear | ShopEntry.FlagCanBuy, Price = 500, GearNameRec = (uint)(100 + i), OwnerChr = 0, Slots = 2 });
            for (int i = 0; i < 12; i++)
                buyState.Sell.Add(new ShopEntry { Id = (ushort)(0x5000 + i), Flags = ShopEntry.FlagIsGear | ShopEntry.FlagSellable, Price = 250, GearNameRec = (uint)(200 + i), OwnerChr = 0, Slots = 4, Ability0 = 0x8001, Ability1 = 0x8002 });

            view.RenderStagedForTest(buyState, text, classic: false);
            harness.Layout();
            var buyBounds = view.PanelBounds;

            buyState.Page = ShopPage.SellList;
            buyState.ActiveTab = 1;
            buyState.ListCursor = 0;
            view.RenderStagedForTest(buyState, text, classic: false);
            harness.Layout();
            var sellBounds = view.PanelBounds;

            Assert.That(sellBounds.height, Is.EqualTo(buyBounds.height).Within(0.5f),
                $"Shop panel height jumped between short Buy ({buyBounds.height:F1}) and long Sell ({sellBounds.height:F1})");
        }

        [Test]
        public void FieldMenuPagesKeepSteadyPanelHeightsAcrossContentChanges()
        {
            using var harness = new PanelHarness(1920, 1080);

            // ItemsPage: Use (20 items) vs Key Items (1 item).
            var itemsPage = new ItemsPage(harness.Root, null);
            var itemsText = new FakeItemsText();
            var itemsState = new ItemsState
            {
                Update = 1,
                Flags = ItemsState.FlagOpen | ItemsState.FlagInputReady | ItemsState.FlagKeyItemsEnabled,
                Focus = ItemsFocus.ItemListUse,
                ListView = ItemsListView.Items,
                CtrlState = 6,
                BarCount = 4,
                BarCursor = 0,
                ListTotal = 20,
                ListRows = 10,
                ListTop = 0,
                ListVisibleRows = 10,
                ListCursor = 0,
                ListPicked = -1,
                ListColumns = 2,
                KeyItemCounter = 1,
            };
            itemsState.BarLabels[0] = Encoding.UTF8.GetBytes("Use");
            itemsState.BarLabels[1] = Encoding.UTF8.GetBytes("Sort");
            itemsState.BarLabels[2] = Encoding.UTF8.GetBytes("Sort Equipment");
            itemsState.BarLabels[3] = Encoding.UTF8.GetBytes("Key Items");
            for (int i = 0; i < 20; i++)
                itemsState.Items[i] = new ItemsListEntry { Id = (ushort)(0x2000 + i), Count = 5, Usable = 1 };
            itemsPage.RenderStagedForTest(itemsState, null, itemsText, classic: false);
            harness.Layout();
            var itemsLong = itemsPage.PanelBounds;

            itemsState.BarCursor = 3;
            itemsState.Focus = ItemsFocus.KeyItems;
            itemsState.ListView = ItemsListView.KeyItems;
            itemsState.ListTotal = 1;
            itemsState.ListRows = 1;
            itemsState.Items[0] = new ItemsListEntry { Id = 0xa000, Count = 1, Usable = 1 };
            itemsPage.RenderStagedForTest(itemsState, null, itemsText, classic: false);
            harness.Layout();
            var itemsShort = itemsPage.PanelBounds;
            itemsPage.Show(false);

            Assert.That(itemsLong.height, Is.GreaterThan(400f), "items panel laid out");
            Assert.That(itemsShort.height, Is.EqualTo(itemsLong.height).Within(0.5f),
                $"Items panel height jumped ({itemsLong.height:F1} -> {itemsShort.height:F1})");

            // AbilitiesPage: 12 abilities vs 1 ability.
            var abPage = new AbilitiesPage(harness.Root, null);
            var abText = new FakeAbilitiesText();
            var abState = new AbilitiesState
            {
                Update = 1,
                Flags = AbilitiesState.FlagOpen | AbilitiesState.FlagListReady,
                Chr = 1,
                Members = 1,
                PlayerPos = 0,
                Mp = 20,
                MaxMp = 40,
                CtrlState = AbilitiesState.CtrlList,
                CursorRow = 0,
                Column = 0,
                VisibleLines = 6,
                TopLine = 0,
                Lines = 6,
                RowCount = 12,
            };
            abState.Players[0] = 1;
            for (int i = 0; i < 12; i++)
                abState.Rows[i] = new AbilitiesRow { Id = (ushort)(0x3010 + i), Category = AbilitiesState.CategoryWhite, Mp = 4, Flags = AbilitiesRow.FlagUsable };
            abPage.RenderStagedForTest(abState, null, abText, classic: false);
            harness.Layout();
            var abLong = abPage.PanelBounds;

            abState.RowCount = 1;
            abState.Lines = 1;
            abPage.RenderStagedForTest(abState, null, abText, classic: false);
            harness.Layout();
            var abShort = abPage.PanelBounds;
            abPage.Show(false);

            Assert.That(abLong.height, Is.GreaterThan(400f), "abilities panel laid out");
            Assert.That(abShort.height, Is.EqualTo(abLong.height).Within(0.5f),
                $"Abilities panel height jumped ({abLong.height:F1} -> {abShort.height:F1})");
        }

        // ---- lane B435 (owner report 2026-12-16 04:6 hiku05: "the formatting on 'Victorious' armour (bottom left of
        // equipment window) is off/broken"): the slot cards' ability cells stay a grid of two columns inside the card ----

        /// <summary>The slot card's shown ability cells, top row first, left to right.</summary>
        private static List<Rect> AbilityCells(VisualElement card)
        {
            var cells = new List<Rect>();
            // the cells sit in two rows under the grid
            foreach (var label in card.Query(className: "equip-slot-ab").ToList())
                if (label.resolvedStyle.display != DisplayStyle.None) cells.Add(label.worldBound);
            cells.Sort((a, b) => a.yMin != b.yMin ? a.yMin.CompareTo(b.yMin) : a.xMin.CompareTo(b.xMin));
            return cells;
        }

        private static string CellsLaidOut(VisualElement card, List<Rect> cells)
        {
            var sb = new StringBuilder();
            sb.Append("card ").Append(card.worldBound).Append(" cells:");
            foreach (var c in cells) sb.Append(' ').Append(c.x).Append(',').Append(c.y).Append(' ').Append(c.width).Append('x').Append(c.height);
            var grid = card.Q(className: "equip-slot-abilities");
            var rs = grid.resolvedStyle;
            sb.Append(" | grid ").Append(grid.worldBound).Append(' ').Append(rs.flexDirection).Append(' ').Append(rs.flexWrap)
              .Append(" min-height ").Append(rs.minHeight).Append(" items ").Append(rs.alignItems).Append(" content ").Append(rs.alignContent);
            if (cells.Count > 0)
            {
                var cs = card.Q(className: "equip-slot-ab").resolvedStyle;
                sb.Append(" | cell 0 width ").Append(cs.width).Append(" basis ").Append(cs.flexBasis).Append(" min ").Append(cs.minWidth)
                  .Append(" max ").Append(cs.maxWidth).Append(" shrink ").Append(cs.flexShrink).Append(' ').Append(cs.whiteSpace);
            }
            return sb.ToString();
        }

        /// <summary>
        /// The cells form <paramref name="rows"/> rows of two (the last may hold one): on a row both share the top line and
        /// the second stands beside the first; each is one line of its 13 px text tall; none leaves the card.
        /// </summary>
        private static void AssertGridOfTwo(VisualElement card, int rows, string what)
        {
            var cells = AbilityCells(card);
            string how = CellsLaidOut(card, cells);
            Assert.That(cells.Count, Is.EqualTo(rows * 2), what + ": cells shown. " + how);
            for (int r = 0; r < rows; r++)
            {
                Rect a = cells[2 * r], b = cells[2 * r + 1];
                Assert.That(Mathf.Abs(a.yMin - b.yMin), Is.LessThan(0.75f), what + $": cells {2 * r} and {2 * r + 1} share a line. " + how);
                Assert.That(b.xMin, Is.GreaterThanOrEqualTo(a.xMax - 0.75f), what + $": cell {2 * r + 1} stands beside cell {2 * r}. " + how);
                Assert.That(Mathf.Abs(a.yMin - card.worldBound.yMin), Is.LessThan(80f), what + $": row {r} starts near the top. " + how);
            }
            foreach (var c in cells)
            {
                Assert.That(c.height, Is.LessThanOrEqualTo(24f), what + ": a cell is one line of text tall. " + how);
                Assert.That(c.width, Is.GreaterThan(40f), what + ": a cell is a column wide. " + how);
            }
            if (rows > 1)
                Assert.That(cells[2].yMin - cells[0].yMin, Is.LessThanOrEqualTo(26f), what + ": the rows follow one another. " + how);
            Rect box = card.worldBound;
            Assert.That(cells.Max(c => c.yMax), Is.LessThanOrEqualTo(box.yMax - 5f), what + ": no cell reaches the card's bottom edge. " + how);
            Assert.That(cells.Max(c => c.xMax), Is.LessThanOrEqualTo(box.xMax - 5f), what + ": no cell reaches the card's right edge. " + how);
        }

        [TestCase(1920, 1080, 0.85f)]
        [TestCase(1920, 1080, 1.00f)]
        [TestCase(1920, 1080, 1.50f)]
        [TestCase(2460, 1343, 0.85f)]
        [TestCase(3440, 1440, 0.80f)]
        [TestCase(2560, 1080, 1.00f)]
        [TestCase(1280, 720, 1.50f)]
        [TestCase(3840, 1080, 1.00f)]
        public void GearSlotCardsKeepTheirAbilitiesInTwoColumnsInsideTheCard(int screenW, int screenH, float uiScale)
        {
            var (pw, ph) = LogicalPanelSize(screenW, screenH, uiScale);
            float scale = screenW / (float)pw; // the player's panel scale (pixels per unit)
            using var harness = new PanelHarness(pw, ph, scale);
            string tag = $"{screenW}x{screenH}@{Mathf.RoundToInt(uiScale * 100)}% (panel {pw}x{ph}, scale {scale:0.###}, harness {harness.PanelScale:0.###})";
            using var page = new EquipmentPage(harness.Root, null);
            var text = new FakeEquipText();

            // a weapon with four abilities, armour with three and an empty slot: the owner's Iron Grip and Victorious
            var s = MakeEquipState(altMode: 0, listOpen: false, entryCount: 2, cursor: -1, first: 0, wornSlots: 4);
            s.WornArmour = MakeGear(0x5010, 200, true, 4, 0, 0x8005, 0x8006, 0x8007, 0xff);
            page.RenderStagedForTest(s, text, classic: false);
            harness.Layout();
            AssertGridOfTwo(page.SlotElement(0), 2, "a weapon of four abilities at " + tag);
            AssertGridOfTwo(page.SlotElement(1), 2, "armour of three abilities and an empty slot at " + tag);

            // one ability and an empty slot each (a plain start of the game)
            s.WornWeapon = MakeGear(0x5000, 100, false, 2, 0, 0x8001, 0xff);
            s.WornArmour = MakeGear(0x5010, 200, true, 2, 0, 0xff, 0xff);
            page.RenderStagedForTest(s, text, classic: false);
            harness.Layout();
            AssertGridOfTwo(page.SlotElement(0), 1, "a weapon of one ability at " + tag);
            AssertGridOfTwo(page.SlotElement(1), 1, "armour of two empty slots at " + tag);

            // the Classic look draws the same cells
            s.WornWeapon = MakeGear(0x5000, 100, false, 4, 0, 0x8001, 0x8002, 0x8003, 0x8004);
            s.WornArmour = MakeGear(0x5010, 200, true, 4, 0, 0x8005, 0x8006, 0x8007, 0xff);
            page.RenderStagedForTest(s, text, classic: true);
            harness.Layout();
            AssertGridOfTwo(page.SlotElement(0), 2, "a Classic weapon of four abilities at " + tag);
            AssertGridOfTwo(page.SlotElement(1), 2, "Classic armour of three abilities and an empty slot at " + tag);
        }

        [Test]
        public void GearSlotCardsTwoColumnsRuleIsInTheStyleSheet()
        {
            string uss = System.IO.File.ReadAllText("Assets/FFXU/Runtime/UI/Resources/ffxu-equipment.uss");
            string Row() => System.Text.RegularExpressions.Regex.Match(uss, @"(?m)^\.equip-slot-row\s*\{([^}]*)\}").Groups[1].Value;
            string Cell() => System.Text.RegularExpressions.Regex.Match(uss, @"(?m)^\.equip-slot-ab\s*\{([^}]*)\}").Groups[1].Value;
            Assert.That(Row(), Does.Contain("flex-direction: row"), "a row holds two cells");
            Assert.That(Row(), Does.Contain("flex-wrap: nowrap"), "and never wraps, however long the names");
            Assert.That(Cell(), Does.Contain("flex-basis: 0"), "the cells share the row");
            Assert.That(Cell(), Does.Contain("min-width: 0"), "a long name gets its ellipsis instead of pushing its neighbour down");
            Assert.That(Cell(), Does.Contain("height: 19px"), "a cell is one line of its 13 px text");
        }

        private static (int pw, int ph) LogicalPanelSize(int screenW, int screenH, float uiScale)
        {
            float ppu = InterfaceScale.PixelsPerUnit(screenW, screenH);
            float panel = InterfaceScale.Panel(uiScale, screenW, screenH);
            float scale = ppu * panel;
            return (Mathf.RoundToInt(screenW / scale), Mathf.RoundToInt(screenH / scale));
        }

        private static void AssertInside(Rect child, Rect parent, string what)
        {
            Assert.That(child.width, Is.GreaterThan(1f), $"{what} width collapsed ({child})");
            Assert.That(child.height, Is.GreaterThan(1f), $"{what} height collapsed ({child})");
            Assert.That(child.xMin, Is.GreaterThanOrEqualTo(parent.xMin - 1.5f), $"{what} clipped left ({child} vs {parent})");
            Assert.That(child.xMax, Is.LessThanOrEqualTo(parent.xMax + 1.5f), $"{what} clipped right ({child} vs {parent})");
            Assert.That(child.yMin, Is.GreaterThanOrEqualTo(parent.yMin - 1.5f), $"{what} clipped top ({child} vs {parent})");
            Assert.That(child.yMax, Is.LessThanOrEqualTo(parent.yMax + 1.5f), $"{what} clipped bottom ({child} vs {parent})");
        }

        [TestCase(1920, 1080, 0.85f)]
        [TestCase(1920, 1080, 1.00f)]
        [TestCase(1920, 1080, 1.25f)]
        [TestCase(1920, 1080, 2.00f)]
        [TestCase(2560, 1080, 0.85f)]
        [TestCase(2560, 1080, 1.00f)]
        [TestCase(2560, 1080, 1.25f)]
        [TestCase(2560, 1080, 2.00f)]
        [TestCase(1280, 960, 0.85f)]
        [TestCase(1280, 960, 1.00f)]
        [TestCase(1280, 960, 1.25f)]
        [TestCase(1280, 960, 2.00f)]
        public void EquipAndShopSteadyAndUnclippedAcrossScalesAndAspects(int screenW, int screenH, float uiScale)
        {
            var (pw, ph) = LogicalPanelSize(screenW, screenH, uiScale);
            var viewport = new Rect(0, 0, pw, ph);
            string tag = $"{screenW}x{screenH}@{Mathf.RoundToInt(uiScale * 100)}%(panel {pw}x{ph})";

            using var harness = new PanelHarness(pw, ph);
            using var page = new EquipmentPage(harness.Root, null);
            var eqText = new FakeEquipText();

            page.RenderStagedForTest(MakeEquipState(altMode: 0, listOpen: true, entryCount: 9, cursor: 7, first: 2, wornSlots: 4), eqText, classic: false);
            harness.Layout();
            var eqW = page.PanelBounds;
            AssertInside(eqW, viewport, $"Equip panel {tag}");
            AssertInside(page.SlotElement(0).worldBound, eqW, $"Equip weapon card {tag}");
            AssertInside(page.SlotElement(1).worldBound, eqW, $"Equip armour card {tag}");
            AssertInside(harness.Root.Q("equip-footer").worldBound, eqW, $"Equip footer {tag}");
            AssertInside(harness.Root.Q("equip-lower").worldBound, eqW, $"Equip lower {tag}");
            Assert.That(page.SlotElement(1).worldBound.yMax, Is.LessThanOrEqualTo(harness.Root.Q("equip-footer").worldBound.yMin + 1f),
                $"Equip armour card overlaps footer at {tag}");

            page.RenderStagedForTest(MakeEquipState(altMode: 1, listOpen: false, entryCount: 5, cursor: -1, first: 0, wornSlots: 1), eqText, classic: false);
            harness.Layout();
            var eqA = page.PanelBounds;
            Assert.That(eqA.height, Is.EqualTo(eqW.height).Within(0.5f), $"Equip height jump at {tag}");
            page.Show(false);

            var shop = new ShopView(harness.Root, null);
            var shopText = new FakeShopText();
            var shopState = new ShopState
            {
                Flags = ShopState.FlagOpen | ShopState.FlagWeaponShop | ShopState.FlagReady | ShopState.FlagInputReady | ShopState.FlagFreeEquipSlot,
                Page = ShopPage.SellList,
                ActiveTab = 1,
                ListCursor = 0,
                ListVisible = 9,
                Gil = 5000,
                EquipUsed = 12,
                EquipMax = 200,
            };
            for (int i = 0; i < 2; i++)
                shopState.Buy.Add(new ShopEntry { Id = (ushort)(10 + i), Flags = ShopEntry.FlagIsGear | ShopEntry.FlagCanBuy, Price = 500, GearNameRec = (uint)(100 + i), OwnerChr = 0, Slots = 2 });
            for (int i = 0; i < 12; i++)
                shopState.Sell.Add(new ShopEntry { Id = (ushort)(0x5000 + i), Flags = ShopEntry.FlagIsGear | ShopEntry.FlagSellable, Price = 250, GearNameRec = (uint)(200 + i), OwnerChr = 0, Slots = 4, Ability0 = 0x8001, Ability1 = 0x8002 });

            shop.RenderStagedForTest(shopState, shopText, classic: false);
            harness.Layout();
            var shSell = shop.PanelBounds;
            AssertInside(shSell, viewport, $"Shop panel {tag}");
            AssertInside(shop.ActionButton.worldBound, shSell, $"Shop Sell button {tag}");
            AssertInside(shop.SellMarkedButton.worldBound, shSell, $"Shop Sell Marked button {tag}");
            AssertInside(harness.Root.Q("shop-footer").worldBound, shSell, $"Shop footer {tag}");

            shopState.Page = ShopPage.BuyList;
            shopState.ActiveTab = 0;
            shop.RenderStagedForTest(shopState, shopText, classic: false);
            harness.Layout();
            var shBuy = shop.PanelBounds;
            Assert.That(shBuy.height, Is.EqualTo(shSell.height).Within(0.5f), $"Shop height jump at {tag}");
        }

        [Test]
        public void StatusAndOverdrivePagesKeepSteadyPanelHeightsAcrossSubPages()
        {
            using var harness = new PanelHarness(1600, 900);
            var text = new FakeSoText();

            var status = new StatusPage(harness.Root, null);
            var st = new StatusPageState
            {
                Update = 1,
                Flags = StatusPageState.FlagOpen | StatusPageState.FlagInputReady | StatusPageState.FlagHasWeapon | StatusPageState.FlagHasArmor,
                ChrId = 0,
                SubPage = -1,
                MemberCount = 4,
                Hp = 520, MaxHp = 520, BaseMaxHp = 520,
                Mp = 40, MaxMp = 40, BaseMaxMp = 40,
            };
            status.RenderStagedForTest(st, null, text, classic: false);
            harness.Layout();
            var stMain = status.PanelBounds;

            st.Flags |= StatusPageState.FlagInSubPage;
            st.SubPage = 0;
            st.SubCommandCount = 4;
            for (int i = 0; i < 4; i++) st.SubCommands[i] = (ushort)(0x3000 + i);
            status.RenderStagedForTest(st, null, text, classic: false);
            harness.Layout();
            var stSub = status.PanelBounds;
            status.Show(false);
            Assert.That(stSub.height, Is.EqualTo(stMain.height).Within(0.5f),
                $"Status panel height jumped ({stMain.height:F1} -> {stSub.height:F1})");

            var od = new OverdrivePage(harness.Root, null);
            var odState = new OverdriveMenuState
            {
                Flags = OverdriveMenuState.FlagOpen | OverdriveMenuState.FlagInputReady,
                ChrId = 0,
                Focus = OverdriveFocus.ModesList,
                BarCursor = 1,
                ModeCount = 17,
                LearnedModeCount = 17,
                ListCursor = 0,
            };
            for (int i = 0; i < 17; i++)
                odState.Modes[i] = new OverdriveModeRecord { ModeId = (byte)i, Flags = OverdriveModeRecord.FlagLearned, GameListIndex = (sbyte)i };
            od.RenderStagedForTest(odState, null, text, classic: false);
            harness.Layout();
            var odModes = od.PanelBounds;

            odState.Focus = OverdriveFocus.OverdrivesList;
            odState.BarCursor = 0;
            odState.TechCount = 2;
            odState.Techs[0] = new OverdriveTechRecord { Id = 0x3001, Kind = OverdriveTechRecord.KindCommand, Learned = 1 };
            odState.Techs[1] = new OverdriveTechRecord { Id = 0x3002, Kind = OverdriveTechRecord.KindCommand, Learned = 1 };
            od.RenderStagedForTest(odState, null, text, classic: false);
            harness.Layout();
            var odTechs = od.PanelBounds;
            od.Show(false);
            Assert.That(odTechs.height, Is.EqualTo(odModes.height).Within(0.5f),
                $"Overdrive panel height jumped ({odModes.height:F1} -> {odTechs.height:F1})");
        }

        private sealed class FakeSoText : IStatusOverdriveText
        {
            public string Raw(byte[] bytes) => bytes != null && bytes.Length > 0 ? Encoding.UTF8.GetString(bytes) : "";
            public string KernelName(int id) => $"K{id:x4}";
            public string KernelHelp(int id) => $"Help {id:x4}";
            public string Member(Snapshot? s, int index) => $"M{index}";
            public string GearName(uint gearNameRec) => $"Gear {gearNameRec}";
        }

        private sealed class FakeItemsText : IItemsTextResolver
        {
            public string Kernel(int id) => $"Item {id:x4}";
            public string KernelHelp(int id) => $"Help {id:x4}";
            public string GearName(long record) => $"Gear {record}";
            public string Member(int index) => $"M{index}";
            public string Raw(byte[] bytes) => Encoding.UTF8.GetString(bytes);
            public int IconOf(int itemId) => -1;
        }

        private sealed class FakeAbilitiesText : IAbilitiesText
        {
            public string Kernel(int id, string fallback) => $"Ab {id:x4}";
            public string KernelHelp(int id) => $"Help {id:x4}";
            public string Member(int index) => $"M{index}";
            public string Raw(byte[] bytes, int length) => Encoding.UTF8.GetString(bytes, 0, Math.Min(bytes.Length, length));
        }

        // ---- review of lane B435: the game's longest ability names fit their cells ----

        /// <summary>Text with the game's longest auto-ability names (a_ability.bin, read with ffx-import cat): English first,
        /// then the longest of French, Spanish, German and Italian. Ids 0x100 up name them in turn.</summary>
        private sealed class LongNamesText : IEquipmentTextResolver
        {
            internal static readonly string[] Names =
            {
                "Break Damage Limit", "Triple Overdrive", "Evade & Counter", "Lightningstrike", "Break MP Limit",
                "Déf physique/magique +10/20 %", "Atq physique +10 %", "Defensa Maldición +", "AntiFuego en apuros",
                "Raritätensammler", "Riserva Parathund",
            };
            public string Kernel(int id) => Names[(id - 0x100) % Names.Length];
            public string GearName(long record) => $"Gear {record}";
            public string Member(int index) => index switch { 0 => "Tidus", 1 => "Yuna", 2 => "Auron", _ => $"M{index}" };
            public string Raw(byte[] bytes) => Encoding.UTF8.GetString(bytes);
        }

        /// <summary>The shown cells of <paramref name="card"/> that cut their name: each cell's text measured by a probe of
        /// its own class sized by the text, beside the cell's width. Null when every name fits.</summary>
        private static string ClippedNames(PanelHarness harness, VisualElement card)
        {
            string worst = null;
            float worstShort = 0.75f;
            foreach (var label in card.Query<Label>(className: "equip-slot-ab").ToList())
            {
                if (label.resolvedStyle.display == DisplayStyle.None) continue;
                var probe = new Label(label.text) { enableRichText = false, pickingMode = PickingMode.Ignore };
                foreach (string c in label.GetClasses()) probe.AddToClassList(c); // the cell's own classes: the long name's too
                probe.style.position = Position.Absolute;
                probe.style.flexBasis = StyleKeyword.Auto;
                probe.style.flexShrink = 0;
                probe.style.minWidth = StyleKeyword.Auto;
                probe.style.whiteSpace = WhiteSpace.NoWrap;
                probe.style.overflow = Overflow.Visible;
                card.Add(probe);
                harness.Layout();
                float need = probe.layout.width, have = label.layout.width;
                probe.RemoveFromHierarchy();
                if (need - have > worstShort)
                {
                    worstShort = need - have;
                    worst = $"'{label.text}' needs {need:0.#} px, its cell has {have:0.#}";
                }
            }
            harness.Layout();
            return worst;
        }

        [TestCase(1920, 1080, 0.85f)]
        [TestCase(1920, 1080, 1.00f)]
        [TestCase(1920, 1080, 1.50f)]
        [TestCase(2460, 1343, 0.85f)]
        [TestCase(1280, 720, 1.50f)]
        [TestCase(1024, 768, 1.00f)]
        [TestCase(1024, 768, 1.50f)]
        [TestCase(1280, 960, 1.50f)]
        public void GearSlotCardsFitTheLongestAbilityNames(int screenW, int screenH, float uiScale)
        {
            var (pw, ph) = LogicalPanelSize(screenW, screenH, uiScale);
            using var harness = new PanelHarness(pw, ph, screenW / (float)pw);
            string tag = $"{screenW}x{screenH}@{Mathf.RoundToInt(uiScale * 100)}% (panel {pw}x{ph})";
            using var page = new EquipmentPage(harness.Root, null);
            var text = new LongNamesText();
            var s = MakeEquipState(altMode: 0, listOpen: false, entryCount: 2, cursor: -1, first: 0, wornSlots: 4);
            foreach (bool classic in new[] { false, true })
                foreach (int first in new[] { 0x100, 0x104, 0x107 })
                {
                    s.WornWeapon = MakeGear(0x5000, 100, false, 4, 0, (ushort)first, (ushort)(first + 1), (ushort)(first + 2), (ushort)(first + 3));
                    s.WornArmour = MakeGear(0x5010, 200, true, 4, 0, (ushort)first, (ushort)(first + 1), (ushort)(first + 2), 0xff);
                    page.RenderStagedForTest(s, text, classic);
                    harness.Layout();
                    string look = classic ? "Classic" : "Remastered";
                    AssertGridOfTwo(page.SlotElement(0), 2, $"a weapon of four long names at {tag}");
                    Assert.That(ClippedNames(harness, page.SlotElement(0)), Is.Null, $"{look} weapon, names from {first:x}, {tag}");
                    Assert.That(ClippedNames(harness, page.SlotElement(1)), Is.Null, $"{look} armour, names from {first:x}, {tag}");
                }
        }

        [Test]
        public void GearSlotCardsSetAVeryLongAbilityNameSmaller()
        {
            using var harness = new PanelHarness(1280, 720);
            using var page = new EquipmentPage(harness.Root, null);
            string uss = System.IO.File.ReadAllText("Assets/FFXU/Runtime/UI/Resources/ffxu-equipment.uss");
            string small = System.Text.RegularExpressions.Regex.Match(uss, @"(?m)^\.equip-slot-ab-long\s*\{([^}]*)\}").Groups[1].Value;
            Assert.That(small, Does.Contain("font-size: 11px"), "a long name has a smaller type to take");
            Assert.That(EquipmentPage.LongAbilityName, Is.EqualTo(20));
            var s = MakeEquipState(altMode: 0, listOpen: false, entryCount: 1, cursor: -1, first: 0, wornSlots: 4);
            s.WornWeapon = MakeGear(0x5000, 100, false, 4, 0, 0x100, 0x105, 0x106, 0x107);
            page.RenderStagedForTest(s, text: new LongNamesText(), classic: false);
            harness.Layout();
            var cells = page.SlotElement(0).Query<Label>(className: "equip-slot-ab").ToList();
            Assert.That(cells[0].ClassListContains("equip-slot-ab-long"), Is.False, cells[0].text + " (18 letters) keeps the type");
            Assert.That(cells[1].ClassListContains("equip-slot-ab-long"), Is.True, cells[1].text + " (28 letters) takes the smaller type");
            Assert.That(cells[1].resolvedStyle.fontSize, Is.EqualTo(11f));
            Assert.That(cells[0].resolvedStyle.fontSize, Is.EqualTo(13f));
        }

    }
}
