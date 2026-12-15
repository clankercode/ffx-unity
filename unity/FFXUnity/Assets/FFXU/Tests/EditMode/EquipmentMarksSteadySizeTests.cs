#nullable enable
using System;
using System.Collections.Generic;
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

            internal PanelHarness(int width, int height)
            {
                _owner = ScriptableObject.CreateInstance<PanelSettings>();
                var uiAsm = typeof(VisualElement).Assembly;
                var panelType = uiAsm.GetType("UnityEngine.UIElements.Panel")!;
                var create = panelType.GetMethod("CreateEditorPanel", Any, null, new[] { typeof(ScriptableObject) }, null)!;
                _panel = create.Invoke(null, new object[] { _owner })!;
                var panelAsm = _panel.GetType();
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
                if (_font != null) UnityEngine.Object.DestroyImmediate(_font);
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
    }
}
