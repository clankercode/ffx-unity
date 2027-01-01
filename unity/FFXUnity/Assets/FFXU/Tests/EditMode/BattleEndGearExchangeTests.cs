// FFXU (lane B386, gear-exchange): EditMode tests for the battle results Gear exchange screen:
// whole-row fit across aspects & UI scales, no hover/scroll flicker (one step per notch),
// matching row facts (dots, gil price, character) and details on both sides, and B372 mirror
// culling on SpoilsModelStage, ReserveGearStage, and LoadingView. Made-up names, ids and prices only.
#nullable enable
using System;
using System.Collections.Generic;
using System.Reflection;
using FFXU.Api;
using FFXU.Interop;
using FFXU.Runtime;
using FFXU.Runtime.Allocation;
using FFXU.Runtime.Setup;
using FFXU.Runtime.UI;
using FFXU.Runtime.EquipmentMarks;
using FFXU.Runtime.UI.Battle;
using FFXU.Runtime.UI.FieldMenu;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UIElements;
using FontAsset = UnityEngine.TextCore.Text.FontAsset;

namespace FFXU.Tests.EditMode
{
    public sealed class BattleEndGearExchangeTests
    {
        private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        private sealed class EditorPanelHost : IDisposable
        {
            private readonly ScriptableObject _owner;
            private readonly object _panel;
            private readonly object _updater;
            private readonly MethodInfo _updatePhase;
            private readonly object _phaseStyles, _phaseLayout, _phaseTransform;
            private readonly FontAsset? _font;
            private readonly GameObject _uiGo;

            internal readonly VisualElement Root;
            internal readonly Ui Ui;

            internal EditorPanelHost(int width, int height)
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
                var baseSheet = Resources.Load<StyleSheet>("ffxu");
                if (baseSheet != null) Root.styleSheets.Add(baseSheet);
                var font = Resources.Load<Font>("Lato-Regular");
                if (font != null)
                {
                    _font = FontAsset.CreateFontAsset(font);
                    if (_font != null)
                        Root.style.unityFontDefinition = new StyleFontDefinition(FontDefinition.FromSDFFont(_font));
                }
                _uiGo = new GameObject("battle-end-test-ui");
                Ui = _uiGo.AddComponent<Ui>();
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
                if (_uiGo != null) UnityEngine.Object.DestroyImmediate(_uiGo);
                if (_panel is IDisposable d) d.Dispose();
                TextCoreTestFonts.Destroy(_font);
                UnityEngine.Object.DestroyImmediate(_owner);
            }
        }

        private static byte[] MakeRecord(ushort id, ushort name, byte chr, bool armor, byte formula, byte power,
            byte crit, byte slots, uint sell, params ushort[] abilities)
        {
            var b = new byte[WonGearCard.RecordBytes];
            b[0] = (byte)id; b[1] = (byte)(id >> 8);
            b[2] = (byte)name; b[3] = (byte)(name >> 8);
            b[4] = chr; b[5] = armor ? (byte)1 : (byte)0;
            b[6] = formula; b[7] = power; b[8] = crit; b[9] = slots;
            for (int i = 0; i < 4; i++)
            {
                ushort a = i < abilities.Length ? abilities[i] : (ushort)0xff;
                b[10 + 2 * i] = (byte)a; b[11 + 2 * i] = (byte)(a >> 8);
            }
            b[20] = (byte)sell; b[21] = (byte)(sell >> 8); b[22] = (byte)(sell >> 16); b[23] = (byte)(sell >> 24);
            return b;
        }

        private static Snapshot MakeExchangeSnapshot(out BattleEnd end, out BattleView bv, int heldCount = 200, int wonCount = 1, int top = 28, int cursor = 0)
        {
            var s = new Snapshot { Save = new Save { Valid = true, Gil = 123456 } };
            s.Menus.MainMask = 0x20000;
            end = new BattleEnd
            {
                Open = true,
                State = 0x20,
                GearFull = true,
                Side = 0,
                Top = top,
                Cursor = cursor,
                CursorWon = 0,
                GearList = heldCount,
            };
            for (int i = 0; i < wonCount; i++)
            {
                end.GearSpoils.Add(new GearSpoil
                {
                    Used = true,
                    Id = (ushort)(0x7000 + i),
                    NameId = (ushort)(100 + i),
                    Character = (byte)(i % 7),
                });
            }
            s.Menus.BattleEnd = end;

            bv = new BattleView { CharacterCount = 7, GearCount = heldCount, GearKana = false };
            for (int c = 0; c < 7; c++)
            {
                bv.Growth[c] = new GrowthInfo { Ap = 1000, NextAp = 5000, Levels = 20, Spent = 0 };
            }
            for (int i = 0; i < heldCount; i++)
            {
                bv.Gear[i] = new GearInfo
                {
                    Id = 0x5000 + i,
                    NameRecord = 200 + i,
                    InUse = true,
                    Flags = 0,
                    Character = i % 7,
                    WornBy = i == top + 1 ? (i % 7) : 0xff,
                };
            }
            return s;
        }

        private static UiText MakeText(BattleEnd end, BattleView bv)
        {
            var text = new UiText();
            var gearDict = (Dictionary<long, string>)typeof(UiText).GetField("_gear", Any)!.GetValue(text)!;
            var kernelDict = (Dictionary<int, string>)typeof(UiText).GetField("_kernel", Any)!.GetValue(text)!;
            foreach (var g in end.GearSpoils)
                gearDict[FfxGame.GearRecord(g)] = "Won Piece " + g.NameId;
            var tmp = new GearSpoil { Used = true, Kana = bv.GearKana };
            for (int i = 0; i < bv.GearCount; i++)
            {
                tmp.NameId = (ushort)bv.Gear[i].NameRecord;
                tmp.Character = (byte)bv.Gear[i].Character;
                gearDict[FfxGame.GearRecord(tmp)] = "Held Piece " + i;
            }
            for (int a = 0x8000; a <= 0x8010; a++)
                kernelDict[a] = "Ability " + (a & 0xff);
            return text;
        }

        [TestCase(1600, 900, TestName = "16:9 UI scale 100%")]
        [TestCase(2133, 900, TestName = "21:9 UI scale 100%")]
        [TestCase(1600, 1200, TestName = "4:3 UI scale 100%")]
        [TestCase(984, 554, TestName = "16:9 UI scale 162%")]
        [TestCase(800, 450, TestName = "16:9 UI scale 200%")]
        public void HeldListShowsOnlyWholeRowsAndMoreLabelsNeverOverlapRows(int width, int height)
        {
            using var host = new EditorPanelHost(width, height);
            BattleEndView.SuppressBackdrop = true;
            SpoilsModelStage.SuppressRender = true;
            using var view = new BattleEndView(host.Root, host.Ui);
            try
            {
                var s = MakeExchangeSnapshot(out var end, out var bv, heldCount: 200, wonCount: 1, top: 28, cursor: 0);
                view.Staged = end;
                view.StagedView = bv;
                view.StagedGearRecords = MakeRecord(0x7000, 100, 4, true, 0, 0, 0, 4, 2718, 0x8001, 0x8002);
                view.StagedHeldGearRecords = MakeHeldRecords(bv);

                var text = MakeText(end, bv);
                view.Render(s, text);
                for (int f = 0; f < 30; f++) { view.Tick(1f / 30f); host.Layout(); }

                var heldCol = view.HeldColumnElement;
                var heldList = host.Root.Q("spoils-held");
                var above = (Label)typeof(BattleEndView).GetField("_above", Any)!.GetValue(view)!;
                var below = (Label)typeof(BattleEndView).GetField("_below", Any)!.GetValue(view)!;

                Assert.That(heldCol.worldBound.height, Is.GreaterThan(100f), "held column must be laid out");
                Assert.That(view.SpoilsFit, Is.True, $"SpoilsFit failed at {width}x{height}");

                var rows = heldList.Query(className: "ui-row").ToList();
                rows.RemoveAll(r => r.resolvedStyle.display == DisplayStyle.None);
                Assert.That(rows.Count, Is.GreaterThanOrEqualTo(1), "at least one whole row visible");

                for (int i = 0; i < rows.Count; i++)
                {
                    Rect r = rows[i].worldBound;
                    Assert.That(r.height, Is.GreaterThanOrEqualTo(24f), $"row {i} has real height");
                    Assert.That(r.yMin, Is.GreaterThanOrEqualTo(above.worldBound.yMax - 0.5f),
                        $"row {i} ({r}) must sit below the '↑ more' label ({above.worldBound}) at {width}x{height}");
                    Assert.That(r.yMax, Is.LessThanOrEqualTo(below.worldBound.yMin + 0.5f),
                        $"row {i} ({r}) must sit above the '↓ more' label ({below.worldBound}) at {width}x{height}");
                    Assert.That(r.yMax, Is.LessThanOrEqualTo(heldCol.worldBound.yMax + 0.5f),
                        $"row {i} ({r}) must not be cut off by held column bottom ({heldCol.worldBound.yMax}) at {width}x{height}");
                }
                Assert.That(below.worldBound.yMax, Is.LessThanOrEqualTo(heldCol.worldBound.yMax + 0.5f),
                    $"'↓ more' ({below.worldBound}) must stay inside held column ({heldCol.worldBound}) at {width}x{height}");
            }
            finally
            {
                BattleEndView.SuppressBackdrop = false;
                SpoilsModelStage.SuppressRender = false;
            }
        }

        [TestCase(1600, 900, TestName = "16:9 UI scale 100%")]
        [TestCase(1067, 600, TestName = "16:9 UI scale 150%")]
        [TestCase(1600, 1200, TestName = "4:3 UI scale 100%")]
        public void TheStolenCardLeavesWholeHeldRowsAndStaysInsideThePanel(int width, int height)
        {
            // lane B430's review, as lane B461 lays it out; lane B536: the Stolen card is not part of the exchange,
            // so in it the card hides (one rule, ExchangeCards) and the held list has the whole row to fit in
            using var host = new EditorPanelHost(width, height);
            BattleEndView.SuppressBackdrop = true;
            SpoilsModelStage.SuppressRender = true;
            using var view = new BattleEndView(host.Root, host.Ui);
            try
            {
                typeof(BattleData).GetMethod("Forget", Any)!.Invoke(BattleData.Shared, null);
                var s = MakeExchangeSnapshot(out var end, out var bv, heldCount: 200, wonCount: 1, top: 28, cursor: 0);
                foreach (var name in new[] { "Tidus", "Yuna", "Auron", "Wakka" })
                    s.Save.Members.Add(new PartyMember { Name = System.Text.Encoding.ASCII.GetBytes(name) });
                // lane B461: a battle's results carry the party's rows (a chest's exchange does not)
                for (short c = 0; c < 3; c++) end.Rows.Add(new BattleEndRow { Character = c, Kind = 2, InParty = true });
                // three steals of the battle by three thieves: two items and a mug
                bv.Stolen[0] = new BattleView.StolenInfo { Actor = 0, Item = 0x2000, Count = 3 };
                bv.Stolen[1] = new BattleView.StolenInfo { Actor = 1, Item = 0x2001, Count = 1 };
                bv.Stolen[2] = new BattleView.StolenInfo { Actor = 2, Gil = 1250 };
                bv.StolenCount = 3;
                view.Staged = end;
                view.StagedView = bv;
                view.StagedGearRecords = MakeRecord(0x7000, 100, 4, true, 0, 0, 0, 4, 2718, 0x8001, 0x8002);
                view.StagedHeldGearRecords = MakeHeldRecords(bv);

                var text = MakeText(end, bv);
                text.DecodeOverrideForTest = (bytes, _) => System.Text.Encoding.ASCII.GetString(bytes);
                var kernel = (Dictionary<int, string>)typeof(UiText).GetField("_kernel", Any)!.GetValue(text)!;
                kernel[0x2000] = "Potion";
                kernel[0x2001] = "Hi-Potion";
                view.Render(s, text);
                for (int f = 0; f < 30; f++) { view.Tick(1f / 30f); host.Layout(); }

                string where = $"{width}x{height}";
                var band = view.StolenElement;
                // Lane B536: in the exchange the Stolen card is hidden with gil and items (it used to stand as a
                // third column between the lists); its rows are still read, off-screen
                Assert.That(band.resolvedStyle.display, Is.EqualTo(DisplayStyle.None), $"{where}: the Stolen card hides in the exchange");
                Assert.That(view.StolenRowsShown, Is.EqualTo(3), $"{where}: one row per steal");
                Assert.That(view.StolenText, Is.EqualTo("0:0x2000 x3 | 1:0x2001 x1 | 2:1250 gil"));

                // the held list is still whole rows that fit their column, and nothing overlaps the band
                var heldCol = view.HeldColumnElement;
                var heldList = host.Root.Q("spoils-held");
                var above = (Label)typeof(BattleEndView).GetField("_above", Any)!.GetValue(view)!;
                var below = (Label)typeof(BattleEndView).GetField("_below", Any)!.GetValue(view)!;
                Assert.That(view.SpoilsFit, Is.True, $"{where}: no row of the spoils reaches past its column");
                Assert.That(view.HeldVisibleRows, Is.GreaterThanOrEqualTo(1), $"{where}: at least one held row fits");
                Assert.That(view.HeldNames.Count, Is.EqualTo(Math.Min(6, view.HeldVisibleRows)), $"{where}: only whole rows");
                var rows = heldList.Query(className: "ui-row").ToList();
                rows.RemoveAll(r => r.resolvedStyle.display == DisplayStyle.None);
                Assert.That(rows.Count, Is.EqualTo(view.HeldNames.Count), $"{where}");
                foreach (var r in rows)
                {
                    Assert.That(r.worldBound.yMin, Is.GreaterThanOrEqualTo(above.worldBound.yMax - 0.5f), $"{where}: below the more label");
                    Assert.That(r.worldBound.yMax, Is.LessThanOrEqualTo(below.worldBound.yMin + 0.5f), $"{where}: above the less label");
                }
                Assert.That(below.worldBound.yMax, Is.LessThanOrEqualTo(heldCol.worldBound.yMax + 0.5f), $"{where}: labels inside the column");
                Assert.That(band.worldBound.yMax, Is.LessThanOrEqualTo(view.SpoilsElement.worldBound.yMax + 0.5f), $"{where}: the hidden stolen card still lies inside the spoils row");

                // and the exchange lists end above the hint row, inside the panel
                Assert.That(heldCol.worldBound.yMax, Is.LessThanOrEqualTo(view.HintElement.worldBound.yMin + 0.5f), $"{where}: above the hint row");
                Assert.That(view.HintElement.worldBound.yMax, Is.LessThanOrEqualTo(view.PanelElement.worldBound.yMax + 0.5f), $"{where}: inside the panel");
                Assert.That(view.HintElement.worldBound.yMax, Is.LessThanOrEqualTo(view.PanelElement.worldBound.yMax + 0.5f), $"{where}: the hint row inside the panel");
                Assert.That(view.HintElement.worldBound.height, Is.GreaterThan(20f), $"{where}: the hint row is not crushed");
            }
            finally
            {
                BattleEndView.SuppressBackdrop = false;
                SpoilsModelStage.SuppressRender = false;
            }
        }

        [TestCase(1600, 900)]
        [TestCase(2738, 1338)]
        public void ExchangeHidesEveryCardThatIsNotPartOfTheExchange(int width, int height)
        {
            // Lane B536 (owner, build 236): in the exchange the gil and items go and the Stolen card stayed,
            // a third column between the lists. One rule for every spoils card: only Equipment held and
            // Equipment won show in the exchange; the others come back when the page leaves it.
            using var host = new EditorPanelHost(width, height);
            BattleEndView.SuppressBackdrop = true;
            SpoilsModelStage.SuppressRender = true;
            using var view = new BattleEndView(host.Root, host.Ui);
            try
            {
                typeof(BattleData).GetMethod("Forget", Any)!.Invoke(BattleData.Shared, null);
                var s = MakeExchangeSnapshot(out var end, out var bv, heldCount: 200, wonCount: 1);
                for (short c = 0; c < 3; c++) end.Rows.Add(new BattleEndRow { Character = c, Kind = 2, InParty = true });
                bv.Stolen[0] = new BattleView.StolenInfo { Actor = 0, Item = 0x2000, Count = 2 };
                bv.StolenCount = 1;
                view.Staged = end;
                view.StagedView = bv;
                view.StagedGearRecords = MakeRecord(0x7000, 100, 4, true, 0, 0, 0, 4, 2718, 0x8001, 0x8002);
                view.StagedHeldGearRecords = MakeHeldRecords(bv);
                var text = MakeText(end, bv);
                text.DecodeOverrideForTest = (bytes, _) => System.Text.Encoding.ASCII.GetString(bytes);
                var kernel = (Dictionary<int, string>)typeof(UiText).GetField("_kernel", Any)!.GetValue(text)!;
                kernel[0x2000] = "Potion";
                // the spoils page (not the exchange): the Stolen card shows, as before
                end.State = 0x1a; end.GearFull = false;
                view.Render(s, text);
                for (int f = 0; f < 30; f++) { view.Tick(1f / 30f); host.Layout(); }
                Assert.That(view.StolenElement.resolvedStyle.display, Is.Not.EqualTo(DisplayStyle.None),
                    $"{width}x{height}: the spoils page shows the Stolen card");
                Assert.That(view.SpoilsElement.worldBound.width, Is.GreaterThan(0f));

                // into the exchange: every card that is not part of it hides, and the two exchange lists stay
                end.State = 0x20; end.GearFull = true;
                view.Render(s, text);
                for (int f = 0; f < 30; f++) { view.Tick(1f / 30f); host.Layout(); }
                foreach (var card in new[] { view.StolenElement, view.GilSectionElement, view.ItemsColumn })
                    Assert.That(ExchangeCards.ShownInExchange(card), Is.False,
                        $"{width}x{height}: {card.name} (classes: {string.Join(",", card.GetClasses())}) is not part of the exchange");
                Assert.That(view.StolenElement.resolvedStyle.display, Is.EqualTo(DisplayStyle.None),
                    $"{width}x{height}: the Stolen card hides in the exchange, like the gil and items (rect {view.StolenElement.worldBound})");
                Assert.That(ExchangeCards.ShownInExchange(view.HeldColumnElement), Is.True, "Equipment held is part of the exchange");
                Assert.That(ExchangeCards.ShownInExchange(view.GearColumn), Is.True, "Equipment won is part of the exchange");
                Assert.That(view.HeldColumnElement.resolvedStyle.display, Is.Not.EqualTo(DisplayStyle.None));
                Assert.That(view.GearColumn.resolvedStyle.display, Is.Not.EqualTo(DisplayStyle.None));
                Assert.That(view.SpoilsFit, Is.True, $"{width}x{height}: the two exchange lists fit without the Stolen card");

                // back out: the card comes back
                end.State = 0x1a; end.GearFull = false;
                view.Render(s, text);
                for (int f = 0; f < 30; f++) { view.Tick(1f / 30f); host.Layout(); }
                Assert.That(view.StolenElement.resolvedStyle.display, Is.Not.EqualTo(DisplayStyle.None),
                    $"{width}x{height}: leaving the exchange brings the Stolen card back");
            }
            finally
            {
                BattleEndView.SuppressBackdrop = false;
                SpoilsModelStage.SuppressRender = false;
            }
        }

        // B536 review: the exchange badge/banner key on the game's exchange state, but the column swap keys on the
        // held list existing. With no held rows read, the page must not sit in the normal spoils layout wearing the
        // exchange's badge: the Stolen card hides with the other non-exchange cards either way.
        [TestCase(1600, 900)]
        [TestCase(2738, 1338)]
        public void ExchangeStateWithNoHeldRowsStillHidesTheNonExchangeCards(int width, int height)
        {
            using var host = new EditorPanelHost(width, height);
            BattleEndView.SuppressBackdrop = true;
            SpoilsModelStage.SuppressRender = true;
            using var view = new BattleEndView(host.Root, host.Ui);
            try
            {
                typeof(BattleData).GetMethod("Forget", Any)!.Invoke(BattleData.Shared, null);
                var s = MakeExchangeSnapshot(out var end, out var bv, heldCount: 0, wonCount: 1);
                for (short c = 0; c < 3; c++) end.Rows.Add(new BattleEndRow { Character = c, Kind = 2, InParty = true });
                bv.Stolen[0] = new BattleView.StolenInfo { Actor = 0, Item = 0x2000, Count = 2 };
                bv.StolenCount = 1;
                view.Staged = end;
                view.StagedView = bv;
                view.StagedGearRecords = MakeRecord(0x7000, 100, 4, true, 0, 0, 0, 4, 2718, 0x8001, 0x8002);
                view.StagedHeldGearRecords = null;
                var text = MakeText(end, bv);
                text.DecodeOverrideForTest = (bytes, _) => System.Text.Encoding.ASCII.GetString(bytes);
                var kernel = (Dictionary<int, string>)typeof(UiText).GetField("_kernel", Any)!.GetValue(text)!;
                kernel[0x2000] = "Potion";
                view.Render(s, text);
                for (int f = 0; f < 30; f++) { view.Tick(1f / 30f); host.Layout(); }
                Assert.That(view.ExchangeOpen, Is.True, $"{width}x{height}: the exchange state shows its badge");
                Assert.That(view.StolenElement.resolvedStyle.display, Is.EqualTo(DisplayStyle.None),
                    $"{width}x{height}: the Stolen card hides in the exchange even before the held list reads");
                // normalCols never cross-faded either (no exchange columns to ride), so both its cards read at
                // opacity 1: display is the same either way, opacity is what kept them visible on stage 08's still
                Assert.That(ExchangeCards.Shows(view.ExchangeOpen, view.GilSectionElement), Is.False,
                    $"{width}x{height}: the gil card is not part of the exchange (one rule, ExchangeCards)");
                Assert.That(ExchangeCards.Shows(view.ExchangeOpen, view.ItemsColumn), Is.False,
                    $"{width}x{height}: the items card is not part of the exchange (one rule, ExchangeCards)");
                Assert.That(ExchangeCards.Shows(view.ExchangeOpen, view.StolenElement), Is.False,
                    $"{width}x{height}: the Stolen card is not part of the exchange (one rule, ExchangeCards)");
            }
            finally
            {
                BattleEndView.SuppressBackdrop = false;
                SpoilsModelStage.SuppressRender = false;
            }
        }

        [Test]
        public void HeldListDisablesHoverSelectAndWheelMovesExactlyOneStepPerNotch()
        {
            using var host = new EditorPanelHost(1600, 900);
            BattleEndView.SuppressBackdrop = true;
            SpoilsModelStage.SuppressRender = true;
            using var view = new BattleEndView(host.Root, host.Ui);
            try
            {
                var s = MakeExchangeSnapshot(out var end, out var bv, heldCount: 50, wonCount: 1, top: 10, cursor: 2);
                view.Staged = end;
                view.StagedView = bv;
                var text = MakeText(end, bv);
                view.Render(s, text);
                host.Layout();
                // lane B461: an exchange's first frame reads the whole held list for one height; the window follows
                view.Tick(1f / 30f);
                host.Layout();

                var heldMenu = (MenuList)typeof(BattleEndView).GetField("_held", Any)!.GetValue(view)!;
                Assert.That(heldMenu.HoverSelects, Is.False,
                    "held list must never hover-select (competing hover taps against wheel scroll caused rapid flicker)");

                var above = (Label)typeof(BattleEndView).GetField("_above", Any)!.GetValue(view)!;
                Assert.That(above.text, Does.Contain("10"), "starts at top=10");

                // Simulate one downward wheel notch on the held column.
                using (var wheel = WheelEvent.GetPooled(new Event { type = EventType.ScrollWheel, delta = new Vector2(0f, 3f) }))
                {
                    wheel.target = view.HeldColumnElement;
                    view.HeldColumnElement.SendEvent(wheel);
                }
                view.Render(s, text);
                host.Layout();
                Assert.That(above.text, Does.Contain("11"), "one downward wheel notch must advance visual top by exactly 1");

                // Re-render with the same game snapshot (game e.Top still 10, e.Cursor still 2): must NOT snap back!
                view.Render(s, text);
                host.Layout();
                Assert.That(above.text, Does.Contain("11"), "scroll position must stay at 11 and never bounce back to 10");

                // Simulate one upward wheel notch: returns cleanly to 10.
                using (var wheelUp = WheelEvent.GetPooled(new Event { type = EventType.ScrollWheel, delta = new Vector2(0f, -3f) }))
                {
                    wheelUp.target = view.HeldColumnElement;
                    view.HeldColumnElement.SendEvent(wheelUp);
                }
                view.Render(s, text);
                host.Layout();
                Assert.That(above.text, Does.Contain("10"), "one upward wheel notch must step back by exactly 1");
            }
            finally
            {
                BattleEndView.SuppressBackdrop = false;
                SpoilsModelStage.SuppressRender = false;
            }
        }

        private static Shader CharacterShader()
        {
            var shader = Resources.Load<Shader>("ClassicCharacter") ?? Shader.Find("FFXU/Classic/Character");
            Assert.That(shader, Is.Not.Null, "ClassicCharacter shader required");
            return shader!;
        }

        private static (ClassicLibrary.Instance Instance, SkinnedMeshRenderer Smr, Mesh Mesh, Material Single, Material Double) MakeMirroredSkinnedGear(string name)
        {
            var shader = CharacterShader();
            var root = new GameObject(name);
            var bone = new GameObject("SkeletonNode_0");
            var smrGo = new GameObject("MeshNode0Shape");
            bone.transform.SetParent(root.transform, false);
            bone.transform.localScale = new Vector3(-1f, 1f, 1f);
            smrGo.transform.SetParent(root.transform, false);

            var mesh = new Mesh();
            mesh.vertices = new[] { Vector3.zero, Vector3.right, Vector3.up, new Vector3(1f, 1f, 0f) };
            mesh.normals = new[] { Vector3.back, Vector3.back, Vector3.back, Vector3.back };
            mesh.subMeshCount = 2;
            mesh.SetTriangles(new[] { 0, 1, 2 }, 0);
            mesh.SetTriangles(new[] { 1, 3, 2 }, 1);
            mesh.boneWeights = new[]
            {
                new BoneWeight { boneIndex0 = 0, weight0 = 1f },
                new BoneWeight { boneIndex0 = 0, weight0 = 1f },
                new BoneWeight { boneIndex0 = 0, weight0 = 1f },
                new BoneWeight { boneIndex0 = 0, weight0 = 1f },
            };
            mesh.bindposes = new[] { Matrix4x4.identity };

            var single = new Material(shader);
            single.SetFloat("_Cull", (float)CullMode.Back);
            var dbl = new Material(shader);
            dbl.SetFloat("_Cull", (float)CullMode.Off);

            var smr = smrGo.AddComponent<SkinnedMeshRenderer>();
            smr.sharedMesh = mesh;
            smr.rootBone = bone.transform;
            smr.bones = new[] { bone.transform };
            smr.sharedMaterials = new[] { single, dbl };

            var inst = new ClassicLibrary.Instance(root);
            inst.Parts.Add(new ClassicLibrary.Part(smr, mesh, default, 0, 0));
            return (inst, smr, mesh, single, dbl);
        }

        [Test]
        public void SpoilsModelStageFlipsSingleSidedCullOnMirroredSkinnedGear()
        {
            var (inst, smr, mesh, single, dbl) = MakeMirroredSkinnedGear("w080-mirrored");
            using var stage = new SpoilsModelStage();
            try
            {
                stage.StageSlotForTest(inst, "w080");
                var draws = stage.DrawsForTest(inst);
                Assert.That(draws.Count, Is.GreaterThanOrEqualTo(2));
                Assert.That(draws[0].Material.GetFloat("_Cull"), Is.EqualTo((float)CullMode.Front),
                    "SpoilsModelStage must flip single-sided _Cull on mirrored skinned gear");
                Assert.That(draws[1].Material.GetFloat("_Cull"), Is.EqualTo((float)CullMode.Off),
                    "SpoilsModelStage must preserve CullMode.Off on double-sided submeshes");
                Assert.That(smr.sharedMaterials[0].GetFloat("_Cull"), Is.EqualTo((float)CullMode.Front));
            }
            finally
            {
                stage.Dispose();
                if (inst.Root != null) UnityEngine.Object.DestroyImmediate(inst.Root);
                UnityEngine.Object.DestroyImmediate(mesh);
                UnityEngine.Object.DestroyImmediate(single);
                UnityEngine.Object.DestroyImmediate(dbl);
            }
        }

        [Test]
        public void ReserveGearStageFlipsSingleSidedCullOnMirroredSkinnedGear()
        {
            var (inst, smr, mesh, single, dbl) = MakeMirroredSkinnedGear("w080-reserve-mirrored");
            var stage = new ReserveGearStage();
            try
            {
                stage.StageForTest(1, "w080", true, inst, 0);
                Assert.That(smr.sharedMaterials[0].GetFloat("_Cull"), Is.EqualTo((float)CullMode.Front),
                    "ReserveGearStage must flip single-sided _Cull on mirrored skinned gear");
                Assert.That(smr.sharedMaterials[1].GetFloat("_Cull"), Is.EqualTo((float)CullMode.Off),
                    "ReserveGearStage must preserve CullMode.Off on double-sided submeshes");
            }
            finally
            {
                stage.Clear();
                if (inst.Root != null) UnityEngine.Object.DestroyImmediate(inst.Root);
                UnityEngine.Object.DestroyImmediate(mesh);
                UnityEngine.Object.DestroyImmediate(single);
                UnityEngine.Object.DestroyImmediate(dbl);
            }
        }

        [Test]
        public void LoadingViewFlipsSingleSidedCullOnMirroredSkinnedShowcaseModel()
        {
            var (inst, smr, mesh, single, dbl) = MakeMirroredSkinnedGear("m006-loading-mirrored");
            var root = new VisualElement();
            var view = new LoadingView(root);
            try
            {
                view.StageForTest(inst, 100.0);
                var draws = view.DrawsForTest(inst);
                Assert.That(draws.Count, Is.GreaterThanOrEqualTo(2));
                Assert.That(draws[0].Material.GetFloat("_Cull"), Is.EqualTo((float)CullMode.Front),
                    "LoadingView must flip single-sided _Cull on mirrored skinned showcase models");
                Assert.That(draws[1].Material.GetFloat("_Cull"), Is.EqualTo((float)CullMode.Off),
                    "LoadingView must preserve CullMode.Off on double-sided submeshes");
                Assert.That(smr.sharedMaterials[0].GetFloat("_Cull"), Is.EqualTo((float)CullMode.Front));
            }
            finally
            {
                view.Dispose();
                if (inst.Root != null) UnityEngine.Object.DestroyImmediate(inst.Root);
                UnityEngine.Object.DestroyImmediate(mesh);
                UnityEngine.Object.DestroyImmediate(single);
                UnityEngine.Object.DestroyImmediate(dbl);
            }
        }

        private static byte[] MakeHeldRecords(BattleView bv)
        {
            var buf = new byte[bv.GearCount * WonGearCard.RecordBytes];
            for (int i = 0; i < bv.GearCount; i++)
            {
                var g = bv.Gear[i];
                bool armor = (i & 1) == 1;
                byte slots = (byte)((i % 4) + 1);
                ushort ab0 = (ushort)(0x8001 + (i % 6));
                ushort ab1 = slots >= 3 ? (ushort)(0x8002 + (i % 6)) : (ushort)0xff;
                uint sell = (uint)(500 + i * 175);
                var rec = MakeRecord((ushort)g.Id, (ushort)g.NameRecord, (byte)g.Character, armor,
                    armor ? (byte)0 : (byte)1, armor ? (byte)0 : (byte)16, 3, slots, sell, ab0, ab1);
                Array.Copy(rec, 0, buf, i * WonGearCard.RecordBytes, WonGearCard.RecordBytes);
            }
            return buf;
        }

        /// <summary>Names for the staged state's two items and seven stolen ones (a test has no game to ask).</summary>
        private static void NameStagedItems(UiText text)
        {
            var kernel = (Dictionary<int, string>)typeof(UiText).GetField("_kernel", Any)!.GetValue(text)!;
            kernel[0x2000] = "Potion"; kernel[0x2049] = "Tetra Element";
            for (int i = 0; i < 7; i++) kernel[0x2020 + i] = "Stolen Item " + i;
        }

        /// <summary>The battle UI self-test's staged exchange (its Stage builder), for a party of joined members.</summary>
        private static Snapshot StagedLikeTheSelfTest(int members, uint apLeft, int steals, out BattleEnd e, out BattleView v)
        {
            var s = new Snapshot { Save = new Save { Valid = true, Gil = 123456 } };
            s.Menus.MainMask = 0x20000;
            var names = new[] { "Tidus", "Yuna", "Auron", "Wakka", "Lulu", "Rikku", "Kimahri" };
            for (byte i = 0; i < 7; i++)
                s.Save.Members.Add(new PartyMember
                {
                    Index = i, Joined = i < members, Name = System.Text.Encoding.ASCII.GetBytes(names[i]),
                    WeaponGear = new GearSpoil { Used = true, NameId = (ushort)(300 + i), Character = i },
                });
            e = new BattleEnd { Open = true, State = 0x20, GearFull = true, GilWon = 1250, GilLeft = 0, GilStep = 25, Side = 0, Cursor = 1, CursorWon = 0, Picked = false, Ap = new byte[4 * BattleView.MaxCharacters] };
            v = new BattleView { CharacterCount = BattleView.MaxCharacters, GearKana = false };
            for (int c = 0; c < BattleView.MaxCharacters; c++) v.Growth[c] = new GrowthInfo { Ap = 1000, NextAp = 5000, Levels = 20, Spent = 0 };
            s.Menus.BattleEnd = e;
            RestageLikeTheSelfTest(s, apLeft, steals, e, v);
            return s;
        }

        private static void RestageLikeTheSelfTest(Snapshot s, uint apLeft, int steals, BattleEnd e, BattleView v)
        {
            e.Rows.Clear(); e.Items.Clear(); e.GearSpoils.Clear(); v.GearCount = 0;
            foreach (var m in s.Save.Members)
            {
                if (!m.Joined || !m.WeaponGear.Used || m.Index >= 8) continue;
                if (e.Rows.Count < 4)
                {
                    e.Rows.Add(new BattleEndRow { Character = m.Index, Kind = 2, InParty = e.Rows.Count < 3 });
                    BitConverter.GetBytes(apLeft).CopyTo(e.Ap, 4 * m.Index);
                }
                for (int copy = 0; copy < 5 && v.GearCount < 24; copy++)
                    v.Gear[v.GearCount++] = new GearInfo
                    {
                        Id = 0x5000 + v.GearCount, NameRecord = m.WeaponGear.NameId, Character = m.WeaponGear.Character,
                        InUse = copy != 3, WornBy = copy == 0 ? m.Index : 0xff,
                    };
                if (e.GearSpoils.Count < 2)
                    e.GearSpoils.Add(new GearSpoil { Id = (ushort)(0xb000 + e.GearSpoils.Count), Used = true, NameId = m.WeaponGear.NameId, Character = m.WeaponGear.Character });
            }
            e.GearList = v.GearCount; e.Top = Math.Max(0, Math.Min(3, v.GearCount - 6));
            e.Items.Add(new ItemStack { Slot = 0, Id = 0x2000, Count = 2 });
            e.Items.Add(new ItemStack { Slot = 1, Id = 0x2049, Count = 1 });
            v.StolenCount = 0;
            for (int i = 0; i < steals; i++) v.Stolen[i] = new BattleView.StolenInfo { Actor = (byte)(i % 7), Item = (ushort)(0x2020 + i), Count = 1 };
            v.StolenCount = steals;
        }

        [TestCase(1600, 900, TestName = "16:9 UI scale 100%")]
        [TestCase(1067, 600, TestName = "16:9 UI scale 150%")]
        public void AMisfitIsReportedByTheListThatIsCutOff(int width, int height)
        {
            // lane B430's review: a self-test that fails on SpoilsFit must say which list is cut off and by how much
            using var host = new EditorPanelHost(width, height);
            BattleEndView.SuppressBackdrop = true;
            SpoilsModelStage.SuppressRender = true;
            using var view = new BattleEndView(host.Root, host.Ui);
            try
            {
                typeof(BattleData).GetMethod("Forget", Any)!.Invoke(BattleData.Shared, null);
                var s = StagedLikeTheSelfTest(3, 0, 0, out var end, out var bv);
                view.Staged = end;
                view.StagedView = bv;
                view.StagedGearRecords = MakeRecord(0xb000, 300, 0, true, 0, 0, 0, 4, 2718, 0x8001, 0x8002);
                view.StagedHeldGearRecords = MakeHeldRecords(bv);
                var text = MakeText(end, bv);
                text.DecodeOverrideForTest = (bytes, _) => System.Text.Encoding.ASCII.GetString(bytes);
                NameStagedItems(text);
                for (int f = 0; f < 40; f++) { view.Render(s, text); view.Tick(1f / 30f); host.Layout(); }

                Assert.That(view.ExchangeOpen, Is.True, $"{width}x{height}: the exchange shows");
                Assert.That(view.SpoilsFit, Is.True, $"{width}x{height}: the staged exchange fits: {view.SpoilsFitReport}");
                Assert.That(view.SpoilsFitReport, Is.Empty, "nothing to report when every list fits");

                // the held list made taller than its column, as a layout that does not fit would leave it
                var heldBox = (VisualElement)typeof(BattleEndView).GetField("_heldBox", Any)!.GetValue(view)!;
                var heldColumn = view.HeldColumnElement;
                heldBox.style.height = heldColumn.worldBound.height + 60f;
                for (int f = 0; f < 3; f++) { view.Tick(1f / 30f); host.Layout(); }
                Assert.That(view.SpoilsFit, Is.False, $"{width}x{height}: the stretched held list does not fit");
                Assert.That(view.SpoilsFitReport, Does.StartWith("the held list ends at ").And.Contain("past its column's"),
                    $"{width}x{height}: the report names the held list and both edges");
            }
            finally
            {
                BattleEndView.SuppressBackdrop = false;
                SpoilsModelStage.SuppressRender = false;
            }
        }

        [Test]
        public void TheSelfTestsStagedExchangeFitsUnderTheBandAtEveryScale()
        {
            // lane B430's review: the battle UI self-test lays the exchange out from a made-up state (a party's
            // weapons held five times over, two of them won, two items) at every UI scale it runs at. With the STOLEN
            // band open under it, a short one and the longest one, every list stays inside its column, the held list
            // keeps two whole rows where it has room for four without the band, and the band ends above the hint row.
            // (Since lane B536 the band is hidden here whatever its length: none, and the longest.)
            var sizes = new (int w, int h, string scale)[]
            {
                (1882, 1059, "16:9 85%"), (1600, 900, "16:9 100%"), (1067, 600, "16:9 150%"),
                (1882, 1412, "4:3 85%"), (1600, 1200, "4:3 100%"), (1067, 800, "4:3 150%"),
            };
            var report = new List<string>();
            var bad = new List<string>();
            int withoutBand = 0;
            bool wasClassic = FFXU.Runtime.Looks.LiveLook.Classic;
            try
            {
                foreach (bool classic in new[] { false, true })
                foreach (var (w, h, scale) in sizes)
                foreach (int steals in new[] { 0, 7 })
                {
                    string where = $"{(classic ? "Classic" : "Remastered")} {scale} {w}x{h}, {steals} steal(s)";
                    using var host = new EditorPanelHost(w, h);
                    BattleEndView.SuppressBackdrop = true;
                    SpoilsModelStage.SuppressRender = true;
                    using var view = new BattleEndView(host.Root, host.Ui);
                    try
                    {
                        typeof(BattleData).GetMethod("Forget", Any)!.Invoke(BattleData.Shared, null);
                        FFXU.Runtime.Looks.LiveLook.Set(classic, "BattleEndGearExchangeTests");
                        var s = StagedLikeTheSelfTest(3, 420, steals, out var end, out var bv);
                        view.Staged = end;
                        view.StagedView = bv;
                        view.StagedGearRecords = MakeRecord(0xb000, 300, 0, true, 0, 0, 0, 4, 2718, 0x8001, 0x8002);
                        view.StagedHeldGearRecords = MakeHeldRecords(bv);
                        var text = MakeText(end, bv);
                        text.DecodeOverrideForTest = (bytes, _) => System.Text.Encoding.ASCII.GetString(bytes);
                        NameStagedItems(text);
                        for (int f = 0; f < 12; f++) { view.Render(s, text); view.Tick(1f / 30f); host.Layout(); }
                        RestageLikeTheSelfTest(s, 0, steals, end, bv);
                        view.StagedHeldGearRecords = MakeHeldRecords(bv);
                        for (int f = 0; f < 40; f++) { view.Render(s, text); view.Tick(1f / 30f); host.Layout(); }

                        var band = view.StolenElement;
                        // Lane B536: in the exchange the Stolen card is hidden like gil and items (it lists its
                        // rows, it just asks for no height), so the band shows nothing here; its rows are still read
                        bool bandShown = band.resolvedStyle.display == DisplayStyle.Flex;
                        int bandRows = view.StolenRowsShown;
                        var heldColumn = view.HeldColumnElement.worldBound;
                        var hint = view.HintElement.worldBound;
                        report.Add($"{where}: held {view.HeldVisibleRows} row(s), band {(bandShown ? bandRows : 0)} row(s), held column {heldColumn.height:0} px");
                        if (steals == 0) withoutBand = view.HeldVisibleRows;

                        void Check(bool ok, string what) { if (!ok) bad.Add($"{where}: {what}"); }
                        Check(view.ExchangeOpen, "the exchange shows");
                        Check(view.SpoilsFit, $"no list reaches past its column: {view.SpoilsFitReport}");
                        Check(view.HeldVisibleRows >= 1, "at least one whole held row fits");
                        Check(view.HeldNames.Count == Math.Min(6, view.HeldVisibleRows), "only whole rows are listed");
                        var rows = host.Root.Q("spoils-held").Query(className: "ui-row").ToList();
                        rows.RemoveAll(r => r.resolvedStyle.display == DisplayStyle.None);
                        Check(rows.Count == view.HeldNames.Count, $"{rows.Count} row(s) drawn for {view.HeldNames.Count} listed");
                        if (steals == 0) { Check(!bandShown, "no steal, no band"); continue; }

                        // the band's rows are still read, and the card hides in the exchange; the held list
                        // keeps the rows it had without the band, because the hidden card asks for no height
                        Check(bandRows >= 1 && bandRows <= steals, $"{bandRows} band row(s) for {steals} steal(s)");
                        Check(!bandShown, "the stolen card hides in the exchange");
                        Check(!ExchangeCards.ShownInExchange(band), "the stolen card is not part of the exchange");
                        Check(view.HeldVisibleRows == withoutBand, $"the held list keeps {withoutBand} row(s) with or without a hidden stolen card");
                        Check(hint.height > 20f, $"the hint row is {hint.height:0} px");
                    }
                    finally
                    {
                        BattleEndView.SuppressBackdrop = false;
                        SpoilsModelStage.SuppressRender = false;
                    }
                }
            }
            finally
            {
                FFXU.Runtime.Looks.LiveLook.Set(wasClassic, "BattleEndGearExchangeTests");
            }
            Assert.That(bad, Is.Empty, string.Join("\n", bad) + "\n" + string.Join("\n", report));
            Assert.Pass(string.Join("\n", report));
        }

        [Test]
        public void HeldRowsShowSlotDotsSellValueAndCharacterLikeWonRows()
        {
            using var host = new EditorPanelHost(1600, 900);
            BattleEndView.SuppressBackdrop = true;
            SpoilsModelStage.SuppressRender = true;
            using var view = new BattleEndView(host.Root, host.Ui);
            try
            {
                var s = MakeExchangeSnapshot(out var end, out var bv, heldCount: 40, wonCount: 1, top: 0, cursor: 0);
                view.Staged = end;
                view.StagedView = bv;
                view.StagedGearRecords = MakeRecord(0x7000, 100, 4, true, 0, 0, 0, 4, 2718, 0x8001, 0x8002);
                view.StagedHeldGearRecords = MakeHeldRecords(bv);

                var text = MakeText(end, bv);
                view.Render(s, text);
                for (int f = 0; f < 5; f++) { view.Tick(1f / 30f); host.Layout(); }

                // Row 0: 1 slot, 1 ability -> "●", sell 500 -> "500 G", Tidus (not worn)
                Assert.That(view.HeldDotsText(0), Is.EqualTo("●"));
                Assert.That(view.HeldValueText(0), Is.EqualTo("500 G"));
                Assert.That(view.HeldOwnerText(0), Is.Not.Empty);
                Assert.That(view.HeldOwnerText(0), Does.Not.Contain("(E)"));

                // Row 1: worn by character 1 (top + 1 in MakeExchangeSnapshot), 2 slots, 1 ability -> "●○"
                Assert.That(view.HeldDotsText(1), Is.EqualTo("●○"));
                Assert.That(view.HeldValueText(1), Is.EqualTo("675 G"));
                Assert.That(view.HeldOwnerText(1), Does.Contain("(E)"));

                // Row 2: 3 slots, 2 abilities -> "●●○"
                Assert.That(view.HeldDotsText(2), Is.EqualTo("●●○"));
                Assert.That(view.HeldValueText(2), Is.EqualTo("850 G"));
            }
            finally
            {
                BattleEndView.SuppressBackdrop = false;
                SpoilsModelStage.SuppressRender = false;
            }
        }

        [Test]
        public void ExchangeShowsHeldAndWonDetailsSimultaneouslyAndTracksHoverAndCursor()
        {
            using var host = new EditorPanelHost(1600, 900);
            BattleEndView.SuppressBackdrop = true;
            SpoilsModelStage.SuppressRender = true;
            using var view = new BattleEndView(host.Root, host.Ui);
            try
            {
                var s = MakeExchangeSnapshot(out var end, out var bv, heldCount: 40, wonCount: 2, top: 0, cursor: 0);
                view.Staged = end;
                view.StagedView = bv;
                var wonBuf = new byte[2 * WonGearCard.RecordBytes];
                Array.Copy(MakeRecord(0x7000, 100, 4, true, 0, 0, 0, 4, 2718, 0x8001, 0x8002), 0, wonBuf, 0, WonGearCard.RecordBytes);
                Array.Copy(MakeRecord(0x7001, 101, 0, false, 1, 16, 3, 3, 9450, 0x8005), 0, wonBuf, WonGearCard.RecordBytes, WonGearCard.RecordBytes);
                view.StagedGearRecords = wonBuf;
                view.StagedHeldGearRecords = MakeHeldRecords(bv);

                var text = MakeText(end, bv);
                view.Render(s, text);
                for (int f = 0; f < 5; f++) { view.Tick(1f / 30f); host.Layout(); }

                // Even with cursor on the held side (Side=0), BOTH held and won inline details show!
                Assert.That(view.InlineDetailsShown, Is.True);
                Assert.That(view.HeldDetailShown, Is.True, "held detail panel must show for cursor held piece");
                Assert.That(view.WonDetailShown, Is.True, "won detail panel must show on RHS even while cursor is on LHS");
                Assert.That(view.HeldDetailText, Does.Contain("Held Piece 0"));
                Assert.That(view.HeldDetailText, Does.Contain("Ability 1"));
                Assert.That(view.HeldDetailSellText, Is.EqualTo("Sells for 500 G"));
                Assert.That(view.WonDetailText, Does.Contain("Won Piece 100"));
                Assert.That(view.WonDetailSellText, Is.EqualTo("Sells for 2,718 G"));

                // Hovering held row 1 (worn piece) updates held detail to show wearer and its own price/abilities.
                view.HoverHeldRowForTest(1);
                Assert.That(view.HeldDetailText, Does.Contain("Held Piece 1"));
                Assert.That(view.HeldDetailText, Does.Contain("worn by"));
                Assert.That(view.HeldDetailSellText, Is.EqualTo("Sells for 675 G"));

                // Hovering won row 1 updates RHS detail without disturbing held detail.
                view.HoverGearRowForTest(1);
                Assert.That(view.WonDetailText, Does.Contain("Won Piece 101"));
                Assert.That(view.WonDetailSellText, Is.EqualTo("Sells for 9,450 G"));
                Assert.That(view.HeldDetailText, Does.Contain("Held Piece 1"));

                // Leaving held hover falls back to keyboard/pad cursor held piece (move cursor to 2).
                view.HoverHeldRowForTest(-1);
                end.Cursor = 2;
                view.Render(s, text);
                Assert.That(view.HeldDetailText, Does.Contain("Held Piece 2"));
                Assert.That(view.HeldDetailSellText, Is.EqualTo("Sells for 850 G"));
            }
            finally
            {
                BattleEndView.SuppressBackdrop = false;
                SpoilsModelStage.SuppressRender = false;
            }
        }

        [Test]
        public void HeldScrollbarSeekClampsAndDoesNotBounce()
        {
            using var host = new EditorPanelHost(1600, 900);
            BattleEndView.SuppressBackdrop = true;
            SpoilsModelStage.SuppressRender = true;
            using var view = new BattleEndView(host.Root, host.Ui);
            try
            {
                var s = MakeExchangeSnapshot(out var end, out var bv, heldCount: 200, wonCount: 1, top: 0, cursor: 0);
                view.Staged = end;
                view.StagedView = bv;
                view.StagedHeldGearRecords = MakeHeldRecords(bv);
                var text = MakeText(end, bv);
                view.Render(s, text);
                for (int f = 0; f < 5; f++) { view.Tick(1f / 30f); host.Layout(); }

                view.SeekHeldTopForTest(120);
                Assert.That(view.HeldViewTop, Is.EqualTo(120));
                Assert.That(view.HeldNames[0], Is.EqualTo("Held Piece 120"));

                // Re-render with unchanged game snapshot (e.Top still 0, e.Cursor still 0): must NOT snap back.
                view.Render(s, text);
                Assert.That(view.HeldViewTop, Is.EqualTo(120));

                // Seeking past the end clamps to total - visibleRows.
                view.SeekHeldTopForTest(999);
                Assert.That(view.HeldViewTop, Is.EqualTo(200 - view.HeldVisibleRows));

                // Moving game cursor via keys/pad re-pins window to keep cursor visible.
                end.Top = 4;
                end.Cursor = 1;
                view.Render(s, text);
                Assert.That(view.HeldViewTop, Is.LessThanOrEqualTo(5));
                Assert.That(view.HeldViewTop + view.HeldVisibleRows, Is.GreaterThan(5));
            }
            finally
            {
                BattleEndView.SuppressBackdrop = false;
                SpoilsModelStage.SuppressRender = false;
            }
        }

        [Test]
        public void ClassicLookTogglesClassOnExchange()
        {
            using var host = new EditorPanelHost(1600, 900);
            BattleEndView.SuppressBackdrop = true;
            SpoilsModelStage.SuppressRender = true;
            using var view = new BattleEndView(host.Root, host.Ui);
            try
            {
                var rootEl = host.Root.Q("battle-results");
                view.TickBackdrop(null, false, classic: true, overlayBlocking: false);
                Assert.That(view.ClassicLookActive, Is.True);
                Assert.That(rootEl.ClassListContains("br-classic"), Is.True);

                view.TickBackdrop(null, false, classic: false, overlayBlocking: false);
                Assert.That(view.ClassicLookActive, Is.False);
                Assert.That(rootEl.ClassListContains("br-classic"), Is.False);
            }
            finally
            {
                BattleEndView.SuppressBackdrop = false;
                SpoilsModelStage.SuppressRender = false;
            }
        }

        [Test]
        public void ExchangeHeldStepUsesPageJumpsAndSingleSteps()
        {
            // Far down -> R2 (0xd1); near down -> Down (0xd0); far up -> L2 (0xc9); near up -> Up (0xc8); on target -> Confirm (0x1c).
            Assert.That(BattleEndView.ExchangeHeldStep(current: 0, target: 20, total: 200, top: 0), Is.EqualTo(0xd1));
            Assert.That(BattleEndView.ExchangeHeldStep(current: 0, target: 3, total: 200, top: 0), Is.EqualTo(0xd0));
            Assert.That(BattleEndView.ExchangeHeldStep(current: 30, target: 10, total: 200, top: 28), Is.EqualTo(0xc9));
            Assert.That(BattleEndView.ExchangeHeldStep(current: 30, target: 28, total: 200, top: 28), Is.EqualTo(0xc8));
            Assert.That(BattleEndView.ExchangeHeldStep(current: 15, target: 15, total: 200, top: 12), Is.EqualTo(0x1c));
        }

        [Test]
        public void WheelDuringScrollbarDragDoesNotFightDrag()
        {
            using var host = new EditorPanelHost(1600, 900);
            BattleEndView.SuppressBackdrop = true;
            SpoilsModelStage.SuppressRender = true;
            using var view = new BattleEndView(host.Root, host.Ui);
            try
            {
                var s = MakeExchangeSnapshot(out var end, out var bv, heldCount: 154, wonCount: 1, top: 0, cursor: 0);
                view.Staged = end;
                view.StagedView = bv;
                view.StagedHeldGearRecords = MakeHeldRecords(bv);
                var text = MakeText(end, bv);
                view.Render(s, text);
                for (int f = 0; f < 5; f++) { view.Tick(1f / 30f); host.Layout(); }

                var track = host.Root.Q("spoils-held-scroll");
                Assert.That(track, Is.Not.Null);
                using (var down = PointerDownEvent.GetPooled(new Event
                {
                    type = EventType.MouseDown,
                    button = 0,
                    mousePosition = track.worldBound.center,
                }))
                {
                    down.target = track;
                    track.SendEvent(down);
                }
                int topDuringDrag = view.HeldViewTop;

                using (var wheel = WheelEvent.GetPooled(new Event { type = EventType.ScrollWheel, delta = new Vector2(0f, 3f) }))
                {
                    wheel.target = view.HeldColumnElement;
                    view.HeldColumnElement.SendEvent(wheel);
                }
                Assert.That(view.HeldViewTop, Is.EqualTo(topDuringDrag),
                    "wheel event while dragging the scrollbar must not fight the drag");

                using (var up = PointerUpEvent.GetPooled(new Event
                {
                    type = EventType.MouseUp,
                    button = 0,
                    mousePosition = track.worldBound.center,
                }))
                {
                    up.target = track;
                    track.SendEvent(up);
                }
            }
            finally
            {
                BattleEndView.SuppressBackdrop = false;
                SpoilsModelStage.SuppressRender = false;
            }
        }

        [Test]
        public void ClickingInactiveHeldRowDoesNotQueueWalkAndConfirm()
        {
            using var host = new EditorPanelHost(1600, 900);
            BattleEndView.SuppressBackdrop = true;
            SpoilsModelStage.SuppressRender = true;
            using var view = new BattleEndView(host.Root, host.Ui);
            try
            {
                var s = MakeExchangeSnapshot(out var end, out var bv, heldCount: 50, wonCount: 1, top: 0, cursor: 0);
                end.Side = 1; // cursor is on Equipment won, nothing picked
                view.Staged = end;
                view.StagedView = bv;
                view.StagedHeldGearRecords = MakeHeldRecords(bv);
                var text = MakeText(end, bv);
                view.Render(s, text);
                for (int f = 0; f < 5; f++) { view.Tick(1f / 30f); host.Layout(); }

                var heldRow2 = host.Root.Q("spoils-held").Q("row-2");
                Assert.That(heldRow2, Is.Not.Null);
                using (var click = ClickEvent.GetPooled(new Event
                {
                    type = EventType.MouseUp,
                    button = 0,
                    mousePosition = heldRow2.worldBound.center,
                }))
                {
                    click.target = heldRow2;
                    heldRow2.SendEvent(click);
                }

                int walkTarget = (int)typeof(BattleEndView).GetField("_heldWalkTarget", Any)!.GetValue(view)!;
                Assert.That(walkTarget, Is.EqualTo(-1),
                    "clicking a held row while Equipment won is active must only switch sides, never queue a walk+confirm");
            }
            finally
            {
                BattleEndView.SuppressBackdrop = false;
                SpoilsModelStage.SuppressRender = false;
            }
        }

        [Test]
        public void ScopeChangeClearsHoverAndWonCursorMatchesGameIndexAfterEmptySlotSwap()
        {
            using var host = new EditorPanelHost(1600, 900);
            BattleEndView.SuppressBackdrop = true;
            SpoilsModelStage.SuppressRender = true;
            using var view = new BattleEndView(host.Root, host.Ui);
            try
            {
                var s = MakeExchangeSnapshot(out var end, out var bv, heldCount: 40, wonCount: 2, top: 0, cursor: 0);
                view.Staged = end;
                view.StagedView = bv;
                var wonBuf = new byte[2 * WonGearCard.RecordBytes];
                Array.Copy(MakeRecord(0x7000, 100, 4, true, 0, 0, 0, 4, 2718, 0x8001), 0, wonBuf, 0, WonGearCard.RecordBytes);
                Array.Copy(MakeRecord(0x7001, 101, 0, false, 1, 16, 3, 3, 9450, 0x8005), 0, wonBuf, WonGearCard.RecordBytes, WonGearCard.RecordBytes);
                view.StagedGearRecords = wonBuf;
                view.StagedHeldGearRecords = MakeHeldRecords(bv);
                var text = MakeText(end, bv);
                view.Render(s, text);
                for (int f = 0; f < 5; f++) { view.Tick(1f / 30f); host.Layout(); }

                // Hover held row 2 via PointerEnterEvent, then change scope (Picked = true) and leave row 2.
                var heldRow2 = host.Root.Q("spoils-held").Q("row-2");
                using (var enter = PointerEnterEvent.GetPooled(new Event { type = EventType.MouseMove, mousePosition = heldRow2.worldBound.center }))
                {
                    enter.target = heldRow2;
                    heldRow2.SendEvent(enter);
                }
                view.Render(s, text);
                Assert.That(view.HeldDetailText, Does.Contain("Held Piece 2"));

                end.Picked = true;
                view.Render(s, text);
                using (var leave = PointerLeaveEvent.GetPooled(new Event { type = EventType.MouseMove, mousePosition = Vector2.zero }))
                {
                    leave.target = heldRow2;
                    heldRow2.SendEvent(leave);
                }
                end.Picked = false;
                end.Cursor = 3;
                view.Render(s, text);
                Assert.That(view.HeldDetailText, Does.Contain("Held Piece 3"),
                    "scope change + mouse leave must never leave _heldHoverRow stuck on row 2");

                // Simulate swapping won slot 0 into an empty held slot: slot 0 becomes Used=false, slot 1 stays Used=true.
                end.GearSpoils[0].Used = false;
                end.Side = 1;
                end.CursorWon = 1;
                view.Render(s, text);
                host.Layout();

                var gearList = host.Root.Q("spoils-gear");
                var gearRow0 = gearList.Q("row-0");
                var gearRow1 = gearList.Q("row-1");
                Assert.That(gearRow1, Is.Not.Null, "slot 1 must remain at visual row 1 when slot 0 is swapped empty");
                Assert.That(gearRow0.ClassListContains("ui-row-selected"), Is.False);
                Assert.That(gearRow1.ClassListContains("ui-row-selected"), Is.True,
                    "drawn cursor on Equipment won must match game CursorWon == 1 after slot 0 becomes empty");
            }
            finally
            {
                BattleEndView.SuppressBackdrop = false;
                SpoilsModelStage.SuppressRender = false;
            }
        }

        [Test]
        public void ScrollControlsIgnoreSideSwitchAndClickPlusKeyNeverDoubleInputs()
        {
            using var host = new EditorPanelHost(1600, 900);
            BattleEndView.SuppressBackdrop = true;
            SpoilsModelStage.SuppressRender = true;
            using var view = new BattleEndView(host.Root, host.Ui);
            try
            {
                var taps = new List<int>();
                var cleared = new List<int>();
                bool playerActed = false;
                view.TapOverride = scan => { taps.Add(scan); return true; };
                view.ClearTapOverride = scan => cleared.Add(scan);
                view.PlayerActedOverride = () => playerActed;

                var s = MakeExchangeSnapshot(out var end, out var bv, heldCount: 154, wonCount: 1, top: 10, cursor: 0);
                end.Side = 1; // won list active
                view.Staged = end;
                view.StagedView = bv;
                view.StagedHeldGearRecords = MakeHeldRecords(bv);
                var text = MakeText(end, bv);
                view.Render(s, text);
                for (int f = 0; f < 5; f++) { view.Tick(1f / 30f); host.Layout(); }

                // Clicking ↑ more, ↓ more, and scrollbar track on the held side while Side == 1 must never send LeftKey.
                var above = (Label)typeof(BattleEndView).GetField("_above", Any)!.GetValue(view)!;
                var below = (Label)typeof(BattleEndView).GetField("_below", Any)!.GetValue(view)!;
                var track = host.Root.Q("spoils-held-scroll");
                foreach (var ctrl in new VisualElement[] { above, below, track })
                {
                    using var click = ClickEvent.GetPooled(new Event
                    {
                        type = EventType.MouseUp,
                        button = 0,
                        mousePosition = ctrl.worldBound.center,
                    });
                    click.target = ctrl;
                    ctrl.SendEvent(click);
                }
                Assert.That(taps, Is.Empty, "scrollbar and ↑/↓ more clicks must never trigger side-switch LeftKey");

                // Click + key on the same frame on active held side: must send zero taps and queue no walk.
                end.Side = 0;
                s.Update = 100;
                view.Render(s, text);
                host.Layout();
                playerActed = true;
                var heldRow2 = host.Root.Q("spoils-held").Q("row-2");
                using (var click = ClickEvent.GetPooled(new Event
                {
                    type = EventType.MouseUp,
                    button = 0,
                    mousePosition = heldRow2.worldBound.center,
                }))
                {
                    click.target = heldRow2;
                    heldRow2.SendEvent(click);
                }
                s.Update = 110;
                view.Render(s, text);
                Assert.That(taps, Is.Empty, "click + key on one frame must never emit competing game taps");

                // Start a multi-step held walk (click row 2 while current is 0), verify it sends a tap, then key cancels it.
                playerActed = false;
                view.SeekHeldTopForTest(30);
                var row3 = host.Root.Q("spoils-held").Q("row-3");
                using (var click = ClickEvent.GetPooled(new Event
                {
                    type = EventType.MouseUp,
                    button = 0,
                    mousePosition = row3.worldBound.center,
                }))
                {
                    click.target = row3;
                    row3.SendEvent(click);
                }
                s.Update = 120;
                view.Render(s, text);
                Assert.That(taps.Count, Is.EqualTo(1), "walk starts with one R2 jump tap");
                Assert.That(taps[0], Is.EqualTo(0xd1), "far target uses R2 jump");

                // Player presses a key on a Tick frame between snapshots: walk must cancel and clear queued taps.
                playerActed = true;
                view.Tick(1f / 60f);
                int walkAfterKey = (int)typeof(BattleEndView).GetField("_heldWalkTarget", Any)!.GetValue(view)!;
                Assert.That(walkAfterKey, Is.EqualTo(-1), "key press during Tick must immediately cancel held walk");
                Assert.That(cleared, Is.Not.Empty, "cancelling an active walk must clear its queued taps");
            }
            finally
            {
                BattleEndView.SuppressBackdrop = false;
                SpoilsModelStage.SuppressRender = false;
            }
        }


        /// <summary>Lane B476: the scan codes of the taps.</summary>
        private static int[] Scans(List<(int Scan, bool Quiet)> taps)
        {
            var scans = new int[taps.Count];
            for (int i = 0; i < taps.Count; i++) scans[i] = taps[i].Scan;
            return scans;
        }

        /// <summary>Lane B476: the taps as "0xd0 quiet, 0x1c sounding", for an assertion's message.</summary>
        private static string Describe(List<(int Scan, bool Quiet)> taps)
        {
            var text = new System.Text.StringBuilder();
            foreach (var tap in taps)
                text.Append(text.Length == 0 ? "" : ", ").Append("0x").Append(tap.Scan.ToString("x")).Append(tap.Quiet ? " quiet" : " sounding");
            return text.ToString();
        }

        /// <summary>
        /// Lane B476: clicks held row <paramref name="row"/> of the held list shown from <paramref name="viewTop"/> (the game's
        /// cursor is on row 10) and renders until the walk to it has confirmed. The game answers each tap the way its key moves
        /// a cursor (Up and Down one row, L2 and R2 one held page of six). Returns the walk's taps with whether each was fed
        /// quiet.
        /// </summary>
        private static List<(int Scan, bool Quiet)> WalkToClickedRow(EditorPanelHost host, BattleEndView view, Snapshot s, BattleEnd end, UiText text,
            int viewTop, int row)
        {
            var taps = new List<(int Scan, bool Quiet)>();
            view.TapQuietOverride = (scan, quiet) => { taps.Add((scan, quiet)); return true; };
            view.PlayerActedOverride = () => false;
            view.Render(s, text);
            for (int f = 0; f < 5; f++) { view.Tick(1f / 30f); host.Layout(); }
            view.SeekHeldTopForTest(viewTop);
            var element = host.Root.Q("spoils-held").Q("row-" + row);
            using (var click = ClickEvent.GetPooled(new Event
            {
                type = EventType.MouseUp,
                button = 0,
                mousePosition = element.worldBound.center,
            }))
            {
                click.target = element;
                element.SendEvent(click);
            }
            uint update = 110;
            for (int step = 0; step < 20; step++)
            {
                s.Update = update;
                update += 6;
                view.Render(s, text);
                host.Layout();
                if (taps.Count == 0) continue;
                int scan = taps[^1].Scan;
                if (scan == 0x1c) break; // on the row: confirmed, the walk is over
                end.Cursor += scan == 0xd0 ? 1 : scan == 0xc8 ? -1 : scan == 0xd1 ? 6 : scan == 0xc9 ? -6 : 0;
            }
            return taps;
        }

        [Test]
        public void AClickedHeldRowWalk_OneCursorSoundPerWalk()
        {
            using var host = new EditorPanelHost(1600, 900);
            BattleEndView.SuppressBackdrop = true;
            SpoilsModelStage.SuppressRender = true;
            using var view = new BattleEndView(host.Root, host.Ui);
            try
            {
                var rule = new CursorSoundWalkRule();
                var s = MakeExchangeSnapshot(out var end, out var bv, heldCount: 154, wonCount: 1, top: 10, cursor: 0);
                view.Staged = end;
                view.StagedView = bv;
                view.StagedHeldGearRecords = MakeHeldRecords(bv);

                // The player clicks the third row below the game's cursor: the walk is Down, Down, Down, Confirm.
                var taps = WalkToClickedRow(host, view, s, end, MakeText(end, bv), viewTop: 10, row: 3);
                Assert.That(Scans(taps), Is.EqualTo(new[] { 0xd0, 0xd0, 0xd0, 0x1c }), "three rows down, then Confirm");
                rule.Begin();
                foreach (var tap in taps) rule.Tap(tap.Scan, tap.Quiet);
                rule.AssertOneCursorSoundPerWalk("the results gear exchange: a clicked held row three rows down");
            }
            finally
            {
                BattleEndView.SuppressBackdrop = false;
                SpoilsModelStage.SuppressRender = false;
            }
        }

        [Test]
        public void AFarClickedHeldRowWalk_OneCursorSoundPerWalk()
        {
            using var host = new EditorPanelHost(1600, 900);
            BattleEndView.SuppressBackdrop = true;
            SpoilsModelStage.SuppressRender = true;
            using var view = new BattleEndView(host.Root, host.Ui);
            try
            {
                // The list was browsed with the wheel (no game taps), so the clicked row is 23 rows from the game's cursor:
                // the walk is R2, R2, R2, Down x5, Confirm.
                var s = MakeExchangeSnapshot(out var end, out var bv, heldCount: 154, wonCount: 1, top: 10, cursor: 0);
                view.Staged = end;
                view.StagedView = bv;
                view.StagedHeldGearRecords = MakeHeldRecords(bv);
                var taps = WalkToClickedRow(host, view, s, end, MakeText(end, bv), viewTop: 30, row: 3);
                Assert.That(Scans(taps), Is.EqualTo(new[] { 0xd1, 0xd1, 0xd1, 0xd0, 0xd0, 0xd0, 0xd0, 0xd0, 0x1c }),
                    "three pages down, five rows, then Confirm");

                int moves = 0, sounding = 0;
                foreach (var tap in taps)
                {
                    if (tap.Scan is not (0xc8 or 0xd0 or 0xc9 or 0xd1)) continue; // Up, Down, L2, R2
                    moves++;
                    if (!tap.Quiet) sounding++;
                }
                Assert.That(moves, Is.EqualTo(8), "every tap that moves the game's cursor is counted");
                Assert.That(sounding, Is.EqualTo(1), "one cursor sound for the walk, however many taps it needs: " + Describe(taps));
                Assert.That(taps[0].Quiet, Is.False, "the walk's first tap is the player's move and sounds");
                Assert.That(taps[^1].Quiet, Is.False, "Confirm is never quiet");
            }
            finally
            {
                BattleEndView.SuppressBackdrop = false;
                SpoilsModelStage.SuppressRender = false;
            }
        }

        [Test]
        public void ShortViewportClassClearsWhenLeavingExchangeOrReopeningNormalResults()
        {
            using var host = new EditorPanelHost(800, 450);
            BattleEndView.SuppressBackdrop = true;
            SpoilsModelStage.SuppressRender = true;
            using var view = new BattleEndView(host.Root, host.Ui);
            try
            {
                var s = MakeExchangeSnapshot(out var end, out var bv, heldCount: 154, wonCount: 1, top: 0, cursor: 0);
                view.Staged = end;
                view.StagedView = bv;
                view.StagedHeldGearRecords = MakeHeldRecords(bv);
                var text = MakeText(end, bv);
                view.Render(s, text);
                for (int f = 0; f < 5; f++) { view.Tick(1f / 30f); host.Layout(); }

                var rootEl = host.Root.Q("battle-results");
                Assert.That(rootEl.ClassListContains("br-short"), Is.True, "short exchange enables .br-short");
                Assert.That(rootEl.style.paddingTop.value.value, Is.EqualTo(8f));

                // Close exchange, resize back to 1600x900, and reopen normal (non-exchange) results: .br-short must clear.
                view.Staged = null;
                s.Menus.MainMask = 0;
                view.Render(s, text);

                host.Root.style.width = 1600;
                host.Root.style.height = 900;
                host.Layout();
                end.GearFull = false;
                end.State = 0x1a;
                s.Menus.MainMask = 0x20000;
                view.Staged = end;
                view.Render(s, text);
                for (int f = 0; f < 5; f++) { view.Tick(1f / 30f); host.Layout(); }

                Assert.That(rootEl.ClassListContains("br-short"), Is.False,
                    ".br-short must not leak from a short-viewport exchange into normal results");
                Assert.That(rootEl.style.paddingTop.value.value, Is.EqualTo(BattleLayout.Margin),
                    "normal results must restore BattleLayout.Margin padding");
            }
            finally
            {
                BattleEndView.SuppressBackdrop = false;
                SpoilsModelStage.SuppressRender = false;
            }
        }

        [Test]
        public void BorderlineInlineDetailHeightDoesNotOscillateBetweenInlineAndFloatingCard()
        {
            using var host = new EditorPanelHost(1600, 610);
            BattleEndView.SuppressBackdrop = true;
            SpoilsModelStage.SuppressRender = true;
            using var view = new BattleEndView(host.Root, host.Ui);
            try
            {
                var s = MakeExchangeSnapshot(out var end, out var bv, heldCount: 154, wonCount: 1, top: 0, cursor: 0);
                // 7 members -> tight = true (rowH = 32 px).
                for (short c = 0; c < 7; c++)
                    end.Rows.Add(new BattleEndRow { Character = c, Kind = 2, InParty = c < 3 });
                view.Staged = end;
                view.StagedView = bv;
                view.StagedGearRecords = MakeRecord(0x7000, 100, 4, false, 2, 16, 3, 4, 2718, 0x8001, 0x8002, 0x8003, 0x8004);
                view.StagedHeldGearRecords = MakeHeldRecords(bv);
                var text = MakeText(end, bv);

                // Make the inline detail box slightly taller than InlineDetailEstH (126 px) as a wrapped/scaled detail can be.
                var heldDetail = typeof(BattleEndView).GetField("_heldDetail", Any)!.GetValue(view)!;
                var heldDetailRoot = (VisualElement)heldDetail.GetType().GetField("Root", Any)!.GetValue(heldDetail)!;
                heldDetailRoot.style.minHeight = 148f;

                view.Render(s, text);
                for (int f = 0; f < 5; f++) { view.Tick(1f / 30f); host.Layout(); }

                // Place the viewport at the exact borderline where InlineDetailEstH (126) fits 3 rows (inline=true),
                // but actual detail height (148+6=154) fits only 2 rows (inline=false).
                var computeAvail = typeof(BattleEndView).GetMethod("ComputeAvailableSpoilsHeight", Any)!;
                var computeChrome = typeof(BattleEndView).GetMethod("ComputeHeldChromeHeight", Any)!;
                float fullH = 31f;
                float availNow = (float)computeAvail.Invoke(view, new object[] { true, true, fullH })!
                    - (float)computeChrome.Invoke(view, Array.Empty<object>())!;
                float targetAvail = 126f + 3f * 32f + 10f; // 232 px: fits 3 rows at est 126, only 2 rows at 154
                float deltaH = targetAvail - availNow;
                host.Root.style.height = Mathf.Clamp(610f + deltaH, 585f, 900f);
                host.Layout();

                int transitions = 0;
                bool last = view.InlineDetailsShown;
                for (int step = 0; step < 20; step++)
                {
                    view.Render(s, text);
                    view.Tick(1f / 30f);
                    host.Layout();
                    if (view.InlineDetailsShown != last)
                    {
                        transitions++;
                        last = view.InlineDetailsShown;
                    }
                }
                Assert.That(transitions, Is.LessThanOrEqualTo(1),
                    $"borderline viewport must settle without oscillating (saw {transitions} inline<->floating flips in 20 steps)");
            }
            finally
            {
                BattleEndView.SuppressBackdrop = false;
                SpoilsModelStage.SuppressRender = false;
            }
        }

        [Test]
        public void SteadyStateExchangeAllocatesZeroBytesPerFrameAndMirrorCullHasNoLeaksOver20Battles()
        {
            // 1. Steady-state allocation check on exchange with 154 held items (idle, hovered, and scrolled).
            if (AllocCounter.Available)
            {
                using var host = new EditorPanelHost(1600, 900);
                BattleEndView.SuppressBackdrop = true;
                SpoilsModelStage.SuppressRender = true;
                using var view = new BattleEndView(host.Root, host.Ui);
                try
                {
                    var s = MakeExchangeSnapshot(out var end, out var bv, heldCount: 154, wonCount: 2, top: 0, cursor: 0);
                    view.Staged = end;
                    view.StagedView = bv;
                    var wonBuf = new byte[2 * WonGearCard.RecordBytes];
                    Array.Copy(MakeRecord(0x7000, 100, 4, true, 0, 0, 0, 4, 2718, 0x8001, 0x8002), 0, wonBuf, 0, WonGearCard.RecordBytes);
                    Array.Copy(MakeRecord(0x7001, 101, 0, false, 1, 16, 3, 3, 9450, 0x8005), 0, wonBuf, WonGearCard.RecordBytes, WonGearCard.RecordBytes);
                    view.StagedGearRecords = wonBuf;
                    view.StagedHeldGearRecords = MakeHeldRecords(bv);
                    var text = MakeText(end, bv);

                    view.Render(s, text);
                    for (int f = 0; f < 30; f++) { view.Render(s, text); view.Tick(1f / 30f); host.Layout(); }

                    view.SeekHeldTopForTest(14);
                    view.HoverHeldRowForTest(2);
                    for (int f = 0; f < 5; f++) { view.Render(s, text); view.Tick(1f / 60f); host.Layout(); }

                    long bytes = Allocations.LeastBytes(() =>
                    {
                        long before = AllocCounter.TotalBytes();
                        for (int f = 0; f < 60; f++)
                        {
                            view.Render(s, text);
                            view.Tick(1f / 60f);
                        }
                        return AllocCounter.Since(before);
                    });
                    Assert.That(bytes, Is.EqualTo(0L),
                        "steady-state exchange Render+Tick with 154 held items (scrolled + hovered) must allocate 0 bytes/frame");
                }
                finally
                {
                    BattleEndView.SuppressBackdrop = false;
                    SpoilsModelStage.SuppressRender = false;
                }
            }

            // 2. Dynamic mirror revision resync + 20-battle disposal soak across SpoilsModelStage, ReserveGearStage, LoadingView.
            static int CountMirrorClones()
            {
                int n = 0;
                foreach (var m in Resources.FindObjectsOfTypeAll<Material>())
                    if (m != null && m.name.EndsWith(" (MirrorCull)", StringComparison.Ordinal)) n++;
                return n;
            }

            int clonesBefore = CountMirrorClones();
            using (var spoilsStage = new SpoilsModelStage())
            {
                for (int battle = 0; battle < 20; battle++)
                {
                    var (inst, smr, mesh, single, dbl) = MakeMirroredSkinnedGear("w080-soak-" + battle);
                    try
                    {
                        // Start unmirrored, stage, then dynamically flip root negative -> Tick must resync cached draws.
                        smr.rootBone.localScale = Vector3.one;
                        spoilsStage.StageSlotForTest(inst, "w080");
                        Assert.That(spoilsStage.DrawsForTest(inst)[0].Material.GetFloat("_Cull"), Is.EqualTo((float)CullMode.Back));
                        inst.Root.transform.localScale = new Vector3(-1f, 1f, 1f);
                        spoilsStage.Tick(1f / 60f, null, open: true);
                        Assert.That(spoilsStage.DrawsForTest(inst)[0].Material.GetFloat("_Cull"), Is.EqualTo((float)CullMode.Front),
                            "SpoilsModelStage.Tick must resync cached draws when mirror revision bumps");
                        spoilsStage.Release();
                    }
                    finally
                    {
                        if (inst.Root != null) UnityEngine.Object.DestroyImmediate(inst.Root);
                        UnityEngine.Object.DestroyImmediate(mesh);
                        UnityEngine.Object.DestroyImmediate(single);
                        UnityEngine.Object.DestroyImmediate(dbl);
                    }
                }
            }
            Assert.That(CountMirrorClones(), Is.EqualTo(clonesBefore), "SpoilsModelStage leaked MirrorCull materials over 20 battles");

            var reserveStage = new ReserveGearStage();
            for (int battle = 0; battle < 20; battle++)
            {
                var (inst, smr, mesh, single, dbl) = MakeMirroredSkinnedGear("w080-reserve-soak-" + battle);
                try
                {
                    var piece = reserveStage.StageForTest(1, "w080", true, inst, 0);
                    Assert.That(smr.sharedMaterials[0].GetFloat("_Cull"), Is.EqualTo((float)CullMode.Front));
                    smr.rootBone.localScale = Vector3.one;
                    piece.Follow.Add((smr.rootBone, smr.rootBone));
                    reserveStage.SyncDetail();
                    Assert.That(smr.sharedMaterials[0].GetFloat("_Cull"), Is.EqualTo((float)CullMode.Back),
                        "ReserveGearStage.SyncDetail must restore CullMode.Back when mirrored bone un-flips");
                    reserveStage.Clear();
                }
                finally
                {
                    if (inst.Root != null) UnityEngine.Object.DestroyImmediate(inst.Root);
                    UnityEngine.Object.DestroyImmediate(mesh);
                    UnityEngine.Object.DestroyImmediate(single);
                    UnityEngine.Object.DestroyImmediate(dbl);
                }
            }
            Assert.That(CountMirrorClones(), Is.EqualTo(clonesBefore), "ReserveGearStage leaked MirrorCull materials over 20 battles");

            var loadingRoot = new VisualElement();
            var loadingView = new LoadingView(loadingRoot);
            var loadingMem = new ShowcaseMemory();
            for (int battle = 0; battle < 20; battle++)
            {
                var (inst, smr, mesh, single, dbl) = MakeMirroredSkinnedGear("m006-loading-soak-" + battle);
                try
                {
                    smr.rootBone.localScale = Vector3.one;
                    loadingView.StageForTest(inst, 100.0 + battle);
                    Assert.That(loadingView.DrawsForTest(inst)[0].Material.GetFloat("_Cull"), Is.EqualTo((float)CullMode.Back));
                    inst.Root.transform.localScale = new Vector3(-1f, 1f, 1f);
                    loadingView.Tick(waiting: true, now: 100.0 + battle + 0.02, library: null, memory: loadingMem, immediate: true, deltaTime: 0.02f);
                    Assert.That(loadingView.DrawsForTest(inst)[0].Material.GetFloat("_Cull"), Is.EqualTo((float)CullMode.Front),
                        "LoadingView.Tick must resync cached draws when mirror revision bumps");
                    loadingView.Clear();
                }
                finally
                {
                    if (inst.Root != null) UnityEngine.Object.DestroyImmediate(inst.Root);
                    UnityEngine.Object.DestroyImmediate(mesh);
                    UnityEngine.Object.DestroyImmediate(single);
                    UnityEngine.Object.DestroyImmediate(dbl);
                }
            }
            loadingView.Dispose();
            Assert.That(CountMirrorClones(), Is.EqualTo(clonesBefore), "LoadingView leaked MirrorCull materials over 20 battles");
        }
        [Test]
        public void ResultsAreABattleSByWhatTheyCarry()
        {
            // Lane B461 review (the lead's two cases). A chest's own gear is a spoil for the exchange and never a drop:
            // a record with no rows, no gil and no drops is a chest's exchange. A battle that gave nothing at all (an
            // aeon's alone, a boss without a reward) carries nothing that tells it from a chest's: that case is the
            // follow-up's (the game's g_AtelMenuOtakaraFlag is not in the snapshot)
            var chest = new BattleEnd { Open = true, State = 0x20, GearFull = true };
            Assert.That(BattleEndView.IsBattleResults(chest), Is.False, "a chest's exchange: its gear is not a drop");
            Assert.That(BattleEndView.IsBattleResults(new BattleEnd { Open = true, State = 0x1c }), Is.False,
                "a battle that gave nothing: not told from a chest's");
            var rows = new BattleEnd();
            rows.Rows.Add(new BattleEndRow { Character = 0, Kind = 2 });
            Assert.That(BattleEndView.IsBattleResults(rows), Is.True, "the party's rows");
            Assert.That(BattleEndView.IsBattleResults(new BattleEnd { GilWon = 120 }), Is.True, "the gil won");
            var drops = new BattleEnd();
            drops.Items.Add(new ItemStack { Id = 0x2010, Count = 1 });
            Assert.That(BattleEndView.IsBattleResults(drops), Is.True, "a drop");
        }

        [Test]
        public void AChestsGearExchangeListsNothingOfAnEarlierBattle()
        {
            // The owner (2026-12-16): a chest opened after a battle showed "Stolen: Rikku, Soft x1" from that battle.
            // The game's own results fields were already empty (no party rows, no gil, no drops): a chest's exchange is
            // not a battle's results, so it shows none of a battle's: not the steals the native side keeps until the
            // next battle, not the AP heading, and its title is the exchange's alone.
            using var host = new EditorPanelHost(1600, 900);
            BattleEndView.SuppressBackdrop = true;
            SpoilsModelStage.SuppressRender = true;
            using var view = new BattleEndView(host.Root, host.Ui);
            try
            {
                typeof(BattleData).GetMethod("Forget", Any)!.Invoke(BattleData.Shared, null);
                var s = MakeExchangeSnapshot(out var end, out var bv, heldCount: 200, wonCount: 1, top: 28, cursor: 0);
                foreach (var name in new[] { "Tidus", "Yuna", "Rikku" })
                    s.Save.Members.Add(new PartyMember { Name = System.Text.Encoding.ASCII.GetBytes(name) });
                bv.Stolen[0] = new BattleView.StolenInfo { Actor = 2, Item = 0x2010, Count = 1 };
                bv.StolenCount = 1;
                view.Staged = end;
                view.StagedView = bv;
                view.StagedGearRecords = MakeRecord(0x7000, 100, 0, true, 0, 0, 0, 4, 2718, 0x8001, 0x8002);
                view.StagedHeldGearRecords = MakeHeldRecords(bv);
                var text = MakeText(end, bv);
                var kernel = (Dictionary<int, string>)typeof(UiText).GetField("_kernel", Any)!.GetValue(text)!;
                kernel[0x2010] = "Soft";
                text.DecodeOverrideForTest = (bytes, _) => System.Text.Encoding.ASCII.GetString(bytes);
                var phase = (VisualElement)typeof(BattleEndView).GetField("_phase", Any)!.GetValue(view)!;
                var bonus = (VisualElement)typeof(BattleEndView).GetField("_bonus", Any)!.GetValue(view)!;
                for (int f = 0; f < 40; f++) { view.Render(s, text); view.Tick(1f / 30f); host.Layout(); }

                Assert.That(view.ExchangeOpen, Is.True, "the exchange shows");
                Assert.That(view.StolenRowsShown, Is.EqualTo(0), "no steal of an earlier battle");
                Assert.That(view.StolenElement.resolvedStyle.display, Is.EqualTo(DisplayStyle.None), "no stolen card");
                Assert.That(view.StolenText, Is.EqualTo(""));
                Assert.That(view.ApSectionElement.resolvedStyle.display, Is.EqualTo(DisplayStyle.None), "no AP section: nothing was earned");
                Assert.That(bonus.resolvedStyle.display, Is.EqualTo(DisplayStyle.None), "no overkill bonus");
                Assert.That(view.TitleText, Is.EqualTo("Gear exchange"), "the title names what is on screen");
                Assert.That((end.Rows.Count, end.GilWon, end.Items.Count), Is.EqualTo((0, 0u, 0)),
                    "the chest's own gear is a spoil for the exchange, never a drop: no battle field is on the record");
                Assert.That(phase.resolvedStyle.display, Is.EqualTo(DisplayStyle.None), "and no phase pill repeats it");
                Assert.That(view.HeldVisibleRows, Is.GreaterThanOrEqualTo(1), "the exchange itself shows");

                // the same exchange as the results of the battle that filled the bag (the party's rows are in them):
                // a battle's results, with that battle's steal
                for (short c = 0; c < 3; c++) end.Rows.Add(new BattleEndRow { Character = c, Kind = 2, InParty = true });
                for (int f = 0; f < 30; f++) { view.Render(s, text); view.Tick(1f / 30f); host.Layout(); }
                Assert.That(view.StolenRowsShown, Is.EqualTo(1), "a battle's results list its steals");
                // Lane B536: the exchange still stands here, so the Stolen card hides in it; it lists its row
                // and asks for no height. (That it shows on the spoils page isExchangeHidesEveryCardThatIsNotPartOfTheExchange's job.)
                Assert.That(view.StolenElement.resolvedStyle.display, Is.EqualTo(DisplayStyle.None), "hidden in the exchange, like gil and items");
                Assert.That(ExchangeCards.Shows(view.ExchangeOpen, view.StolenElement), Is.False);
                Assert.That(view.ApSectionElement.resolvedStyle.display, Is.Not.EqualTo(DisplayStyle.None), "with its AP section");
                Assert.That(view.TitleText, Is.EqualTo("Battle results"));

                // Lane B461 review: a battle no party member took a turn in (an aeon's alone) has no rows. Its gil and
                // its drops are still a battle's results: so is its title, and its steal is listed
                end.Rows.Clear();
                end.GilWon = 120;
                end.Items.Add(new ItemStack { Id = 0x2010, Count = 1 });
                for (int f = 0; f < 30; f++) { view.Render(s, text); view.Tick(1f / 30f); host.Layout(); }
                Assert.That(view.StolenRowsShown, Is.EqualTo(1), "a battle without party rows lists its own steal");
                Assert.That(view.TitleText, Is.EqualTo("Battle results"), "gil and drops won are a battle's results, not a chest's");
            }
            finally
            {
                BattleEndView.SuppressBackdrop = false;
                SpoilsModelStage.SuppressRender = false;
            }
        }

        [TestCase(1600, 900, TestName = "16:9 UI scale 100%")]
        [TestCase(984, 554, TestName = "16:9 UI scale 162%")]
        public void TheHeldListKeepsOneHeightFromTheTopOfTheListToItsBottom(int width, int height)
        {
            // The owner (2026-12-16): the exchange "can change size when scrolling". A gear row that does not fit on one
            // line runs on two, and every row of its list took the two-line height while one was shown: the list, its
            // column and the panel grew and shrank as such rows scrolled in and out. One reading of the whole list now
            // decides the height, and it is kept for the whole time the list can be scrolled.
            using var host = new EditorPanelHost(width, height);
            BattleEndView.SuppressBackdrop = true;
            SpoilsModelStage.SuppressRender = true;
            using var view = new BattleEndView(host.Root, host.Ui);
            try
            {
                typeof(BattleData).GetMethod("Forget", Any)!.Invoke(BattleData.Shared, null);
                var s = MakeExchangeSnapshot(out var end, out var bv, heldCount: 200, wonCount: 1, top: 0, cursor: 0);
                view.Staged = end;
                view.StagedView = bv;
                view.StagedGearRecords = MakeRecord(0x7000, 100, 0, true, 0, 0, 0, 4, 2718, 0x8001, 0x8002);
                view.StagedHeldGearRecords = MakeHeldRecords(bv);
                var text = MakeText(end, bv);
                // rows 90 to 97 are the long ones: two lines wherever they show, one everywhere else
                var gearDict = (Dictionary<long, string>)typeof(UiText).GetField("_gear", Any)!.GetValue(text)!;
                var tmp = new GearSpoil { Used = true, Kana = bv.GearKana };
                for (int i = 90; i < 98; i++)
                {
                    tmp.NameId = (ushort)bv.Gear[i].NameRecord;
                    tmp.Character = (byte)bv.Gear[i].Character;
                    gearDict[FfxGame.GearRecord(tmp)] = "Twin Lance of the Farplane, Moonlit over the Calm Lands, "
                        + "the Monster Arena and the Omega Ruins, " + i;
                }
                for (int f = 0; f < 40; f++) { view.Render(s, text); view.Tick(1f / 30f); host.Layout(); }
                string where = $"{width}x{height}";
                Assert.That(view.ExchangeOpen, Is.True, where);
                Assert.That(view.HeldRowsTwoLine, Is.True, $"{where}: the list has rows on two lines");

                (float panel, float column, float list, float full) At(int first)
                {
                    view.SeekHeldTopForTest(first);
                    // read once the panel's own animations (its opening, the gear-full banner) have ended
                    int frames = 0;
                    do { view.Render(s, text); view.Tick(1f / 30f); host.Layout(); }
                    while (++frames < 400 && (frames < 20 || view.IsAnimatingForTest));
                    var held = host.Root.Q("spoils-held");
                    var full = host.Root.Q(className: "br-full-box");
                    return (view.PanelElement.worldBound.height, view.HeldColumnElement.worldBound.height,
                        held != null ? held.worldBound.height : 0f, full != null ? full.worldBound.height : 0f);
                }
                var top = At(0);
                var middle = At(93);
                var bottom = At(200);
                var gapMiddle = Math.Abs(middle.panel - top.panel) + Math.Abs(middle.column - top.column)
                    + Math.Abs(middle.list - top.list);
                Assert.That(gapMiddle, Is.LessThan(0.5f), $"{where}: the middle of the list, where the long rows are,"
                    + $" has the top's heights: panel {top.panel:0.0}/{middle.panel:0.0},"
                    + $" column {top.column:0.0}/{middle.column:0.0}, list {top.list:0.0}/{middle.list:0.0},"
                    + $" banner {top.full:0.0}/{middle.full:0.0}");
                var gapEnd = Math.Abs(bottom.panel - top.panel) + Math.Abs(bottom.column - top.column)
                    + Math.Abs(bottom.list - top.list);
                Assert.That(gapEnd, Is.LessThan(0.5f), $"{where}: the end of the list has the top's heights");
                Assert.That(view.HeldVisibleRows, Is.GreaterThanOrEqualTo(1), $"{where}: whole rows show");
                Assert.That(view.IsAnimatingForTest, Is.False, $"{where}: the panel's animations end");
                // the gear-full banner is as tall as its text at every UI scale: before lane B461 a label under 24 px
                // was fought over by its estimate and its reading, and the panel shrank for seconds
                var fullLabel = host.Root.Q<Label>(className: "br-full");
                Assert.That(fullLabel, Is.Not.Null, $"{where}: the gear-full banner shows");
                Assert.That(top.full, Is.EqualTo(fullLabel!.worldBound.height).Within(1f),
                    $"{where}: the gear-full banner is as tall as its text ({top.full:0.0} / {fullLabel.worldBound.height:0.0})");
            }
            finally
            {
                BattleEndView.SuppressBackdrop = false;
                SpoilsModelStage.SuppressRender = false;
            }
        }

        [TestCase(1600, 900, TestName = "16:9 UI scale 100%")]
        [TestCase(984, 554, TestName = "16:9 UI scale 162%")]
        public void EveryShownHeldRowEndsWhereTheMoreLabelBeginsOnEveryFrameOfAScroll(int width, int height)
        {
            // Lane B461: the list of the test above (rows 90 to 97 run on two lines wherever they show), scrolled down row
            // by row and back, a frame each. On every frame each row shown ends no lower than where "↓ N more" begins and
            // starts no higher than where "↑ N more" ends. Before lane B461 the scroll back from the rows on two lines ran
            // the rows' height from 48 px down to 36 while the box had already taken six rows' worth: for those frames the
            // last rows ran under the label (the box clipped them). One height for the whole list leaves nothing to run.
            using var host = new EditorPanelHost(width, height);
            BattleEndView.SuppressBackdrop = true;
            SpoilsModelStage.SuppressRender = true;
            using var view = new BattleEndView(host.Root, host.Ui);
            try
            {
                typeof(BattleData).GetMethod("Forget", Any)!.Invoke(BattleData.Shared, null);
                var s = MakeExchangeSnapshot(out var end, out var bv, heldCount: 200, wonCount: 1, top: 0, cursor: 0);
                view.Staged = end;
                view.StagedView = bv;
                view.StagedGearRecords = MakeRecord(0x7000, 100, 0, true, 0, 0, 0, 4, 2718, 0x8001, 0x8002);
                view.StagedHeldGearRecords = MakeHeldRecords(bv);
                var text = MakeText(end, bv);
                var gearDict = (Dictionary<long, string>)typeof(UiText).GetField("_gear", Any)!.GetValue(text)!;
                var tmp = new GearSpoil { Used = true, Kana = bv.GearKana };
                for (int i = 90; i < 98; i++)
                {
                    tmp.NameId = (ushort)bv.Gear[i].NameRecord;
                    tmp.Character = (byte)bv.Gear[i].Character;
                    gearDict[FfxGame.GearRecord(tmp)] = "Twin Lance of the Farplane, Moonlit over the Calm Lands, "
                        + "the Monster Arena and the Omega Ruins, " + i;
                }
                int frames = 0;
                // the screen's opening, the gear-full banner: read and scroll once the panel's own animations have ended
                do { view.Render(s, text); view.Tick(1f / 30f); host.Layout(); }
                while (++frames < 400 && (frames < 40 || view.IsAnimatingForTest));
                string where = $"{width}x{height}";
                var above = (VisualElement)typeof(BattleEndView).GetField("_above", Any)!.GetValue(view)!;
                var below = (VisualElement)typeof(BattleEndView).GetField("_below", Any)!.GetValue(view)!;
                var list = host.Root.Q("spoils-held");
                Assert.That(list, Is.Not.Null, where);
                int frame = 0;
                void ScrollTo(int first)
                {
                    view.SeekHeldTopForTest(first);
                    view.Render(s, text); view.Tick(1f / 30f); host.Layout();
                    frame++;
                    int i = -1;
                    foreach (VisualElement row in list.Query(className: "ui-row").Build())
                    {
                        i++;
                        if (row.resolvedStyle.display == DisplayStyle.None) continue;
                        Rect r = row.worldBound;
                        if (r.height <= 0f) continue;
                        string at = $"{where}: frame {frame} of the scroll, first row {first}, row {i}";
                        Assert.That(r.yMin, Is.GreaterThanOrEqualTo(above.worldBound.yMax - 0.5f),
                            $"{at} starts at {r.yMin:0.0} under ↑ more, which ends at {above.worldBound.yMax:0.0}");
                        Assert.That(r.yMax, Is.LessThanOrEqualTo(below.worldBound.yMin + 0.5f),
                            $"{at} ends at {r.yMax:0.0}, {r.yMax - below.worldBound.yMin:0.0} px under ↓ more,"
                            + $" which begins at {below.worldBound.yMin:0.0}");
                    }
                }
                for (int first = 0; first <= 110; first++) ScrollTo(first);
                for (int first = 110; first >= 0; first--) ScrollTo(first);
                TestContext.WriteLine($"{where}: {frame} frames of scrolling, every shown row between the two labels;"
                    + $" two-line {view.HeldRowsTwoLine}, rows shown {view.HeldVisibleRows}");
                Assert.That(frame, Is.EqualTo(222), $"{where}: the list was scrolled down to row 110 and back, a frame each");
            }
            finally
            {
                BattleEndView.SuppressBackdrop = false;
                SpoilsModelStage.SuppressRender = false;
            }
        }

        // ---- lane B461's review: the exchange's panel keeps one height ----

        /// <summary>A frame as the game runs it at 60 Hz: the snapshot is shown, the view ticks, UI Toolkit lays out.</summary>
        private static void Frame(EditorPanelHost host, BattleEndView view, Snapshot s, UiText text)
        {
            view.Render(s, text);
            view.Tick(1f / 60f);
            host.Layout();
        }

        /// <summary>Frames until the view's own animations have ended, and never fewer than <paramref name="atLeast"/>.</summary>
        private static int Settle(EditorPanelHost host, BattleEndView view, Snapshot s, UiText text, int atLeast, int most = 900)
        {
            int frames = 0;
            do { Frame(host, view, s, text); } while (++frames < most && (frames < atLeast || view.IsAnimatingForTest));
            return frames;
        }

        private static float Height(VisualElement e) => e != null ? e.worldBound.height : 0f;

        /// <summary>Shown and no longer transparent.</summary>
        private static bool Whole(VisualElement e)
            => e != null && e.resolvedStyle.display != DisplayStyle.None && e.resolvedStyle.opacity >= 0.999f;

        /// <summary>A party member the game lists after the results' first frame (their row joins while the panel fades in).</summary>
        private static void AddReserveRow(BattleEnd end, byte character)
        {
            end.Rows.Add(new BattleEndRow { Character = character, Kind = 2, InParty = false });
            BitConverter.GetBytes(0u).CopyTo(end.Ap, 4 * character);
        }

        [TestCase(1600, 900, TestName = "16:9 UI scale 100%")]
        [TestCase(1600, 1200, TestName = "4:3 UI scale 100%")]
        public void HoveringAHeldRowNeverChangesTheHeightsWhateverItsDetailHas(int width, int height)
        {
            // Lane B461's review: the spoils row's target height counted the detailed record's own detail (a stats line, a
            // formula line when it has one, one or two ability rows), so the pointer moving down the list resized the held
            // column and the panel a line at a time (live, 2026-12-17: 695 -> 715 -> 695 px, in a frame each). The owner
            // (2026-12-16): the page must not change size. Every detail now has the tallest one's height.
            using var host = new EditorPanelHost(width, height);
            BattleEndView.SuppressBackdrop = true;
            SpoilsModelStage.SuppressRender = true;
            using var view = new BattleEndView(host.Root, host.Ui);
            try
            {
                typeof(BattleData).GetMethod("Forget", Any)!.Invoke(BattleData.Shared, null);
                const int pieces = 12;
                var s = MakeExchangeSnapshot(out var end, out var bv, heldCount: pieces, wonCount: 2, top: 0, cursor: 0);
                // four pieces each: a stats line only; one ability row; a formula line and two ability rows
                var held = new byte[pieces * WonGearCard.RecordBytes];
                for (int i = 0; i < pieces; i++)
                {
                    var g = bv.Gear[i];
                    byte[] rec = i < 4 ? MakeRecord((ushort)g.Id, (ushort)g.NameRecord, (byte)g.Character, true, 0, 0, 0, 2, 500)
                        : i < 8 ? MakeRecord((ushort)g.Id, (ushort)g.NameRecord, (byte)g.Character, false, 1, 16, 3, 2, 900, 0x8001)
                        : MakeRecord((ushort)g.Id, (ushort)g.NameRecord, (byte)g.Character, false, 1, 16, 3, 4, 1500, 0x8001, 0x8002, 0x8003, 0x8004);
                    Array.Copy(rec, 0, held, i * WonGearCard.RecordBytes, WonGearCard.RecordBytes);
                }
                var won = new byte[2 * WonGearCard.RecordBytes];
                Array.Copy(MakeRecord(0x7000, 100, 0, true, 0, 0, 0, 4, 2718, 0x8001, 0x8002), 0, won, 0, WonGearCard.RecordBytes);
                Array.Copy(MakeRecord(0x7001, 101, 0, false, 1, 16, 3, 3, 9450, 0x8005), 0, won, WonGearCard.RecordBytes, WonGearCard.RecordBytes);
                view.Staged = end;
                view.StagedView = bv;
                view.StagedGearRecords = won;
                view.StagedHeldGearRecords = held;
                var text = MakeText(end, bv);
                Settle(host, view, s, text, 60);
                string where = $"{width}x{height}";
                Assert.That(view.ExchangeOpen, Is.True, where);
                Assert.That(view.InlineDetailsShown, Is.True, $"{where}: the details are inline");

                float panel0 = Height(view.PanelElement), column0 = Height(view.HeldColumnElement);
                Assert.That(view.HeldDetailShown, Is.True, $"{where}: the cursor's piece has its detail");
                object detail = typeof(BattleEndView).GetField("_heldDetail", Any)!.GetValue(view);
                var detailRoot = detail?.GetType().GetField("Root", Any)?.GetValue(detail) as VisualElement;
                var heights = new System.Text.StringBuilder();
                float worstPanel = 0f, worstColumn = 0f;
                float tallest = 0f;
                for (int piece = 0; piece < pieces; piece++)
                {
                    // the piece is the first row where the list can be scrolled to, and the last where it cannot
                    int top = Math.Max(0, Math.Min(piece - 1, Math.Max(0, pieces - view.HeldVisibleRows)));
                    view.SeekHeldTopForTest(top);
                    view.HoverHeldRowForTest(piece - top);
                    Settle(host, view, s, text, 4);
                    Assert.That(view.HeldDetailText, Does.Contain("Held Piece " + piece), $"{where}: piece {piece} is the one detailed");
                    float panel = Height(view.PanelElement), column = Height(view.HeldColumnElement);
                    tallest = Math.Max(tallest, Height(detailRoot));
                    worstPanel = Math.Max(worstPanel, Math.Abs(panel - panel0));
                    worstColumn = Math.Max(worstColumn, Math.Abs(column - column0));
                    heights.Append($" piece {piece}: {panel:0.0}/{column:0.0} (detail {Height(detailRoot):0.0})");
                }
                Assert.That(tallest, Is.GreaterThan(60f), $"{where}: the pieces' details are read (tallest {tallest:0.0} px)");
                Assert.That(worstPanel, Is.LessThanOrEqualTo(0.05f), $"{where}: with no pointer on the list the panel is {panel0:0.0} px;"
                    + $" a pointer on a row moved it by up to {worstPanel:0.0} px (panel/column/detail per piece):{heights}");
                Assert.That(worstColumn, Is.LessThanOrEqualTo(0.05f), $"{where}: the held column keeps its height under the pointer:{heights}");
            }
            finally
            {
                BattleEndView.SuppressBackdrop = false;
                SpoilsModelStage.SuppressRender = false;
            }
        }

        [TestCase(1600, 900, TestName = "16:9 UI scale 100%")]
        [TestCase(1600, 1200, TestName = "4:3 UI scale 100%")]
        public void NothingOfThePanelMovesOnceTheHeldColumnIsVisible(int width, int height)
        {
            // Lane B461's review: the cross-fade into the exchange started on its first frame, with the spoils row's height
            // worked out from an estimate of a detail and of rows not read yet; the list was read while the column faded
            // in, so the panel grew about 36 px after the held column was whole (live, 2026-12-17: 653.8 -> 692.5 px). The
            // cross-fade now starts once the exchange's layout is final, and waits at its half until the panel stands still.
            using var host = new EditorPanelHost(width, height);
            BattleEndView.SuppressBackdrop = true;
            SpoilsModelStage.SuppressRender = true;
            using var view = new BattleEndView(host.Root, host.Ui);
            try
            {
                typeof(BattleData).GetMethod("Forget", Any)!.Invoke(BattleData.Shared, null);
                var s = StagedLikeTheSelfTest(3, 0, 0, out var end, out var bv);
                view.Staged = end;
                view.StagedView = bv;
                view.StagedGearRecords = MakeRecord(0xb000, 300, 0, true, 0, 0, 0, 4, 2718, 0x8001, 0x8002);
                view.StagedHeldGearRecords = MakeHeldRecords(bv);
                var text = MakeText(end, bv);
                text.DecodeOverrideForTest = (bytes, _) => System.Text.Encoding.ASCII.GetString(bytes);
                NameStagedItems(text);
                // the battle's results first (AP, gil, drops), as the game shows them before it asks about the equipment
                end.State = 0x1c; end.GearFull = false;
                Settle(host, view, s, text, 90);
                string where = $"{width}x{height}";
                Assert.That(view.ExchangeOpen, Is.False, $"{where}: the results are not the exchange");
                float results = Height(view.PanelElement);
                // the game asks for the exchange
                end.State = 0x20; end.GearFull = true;
                var heldColumn = view.HeldColumnElement;
                var log = new System.Text.StringBuilder();
                float lastPanel = -1f, lastOpacity = -1f, whole = float.NaN, worst = 0f;
                int wholeAt = -1, worstAt = -1, f;
                for (f = 0; f < 900; f++)
                {
                    Frame(host, view, s, text);
                    float panel = Height(view.PanelElement), opacity = heldColumn.resolvedStyle.opacity;
                    if (Math.Abs(panel - lastPanel) > 0.01f || Math.Abs(opacity - lastOpacity) > 0.01f)
                    {
                        if (log.Length < 9000) log.Append($" [{f}: {panel:0.0} px, {opacity:0.00}]");
                        lastPanel = panel; lastOpacity = opacity;
                    }
                    if (wholeAt < 0)
                    {
                        if (Whole(heldColumn)) { whole = panel; wholeAt = f; }
                    }
                    else if (Math.Abs(panel - whole) > worst)
                    {
                        worst = Math.Abs(panel - whole); worstAt = f;
                    }
                    if (wholeAt >= 0 && f - wholeAt >= 240 && !view.IsAnimatingForTest) break;
                }
                Assert.That(view.ExchangeOpen, Is.True, $"{where}: the exchange shows");
                Assert.That(wholeAt, Is.GreaterThanOrEqualTo(0), $"{where}: the held column comes to be whole on screen"
                    + $" (results {results:0.0} px; frames, panel px, held column's opacity):{log}");
                Assert.That(f - wholeAt, Is.GreaterThanOrEqualTo(240), $"{where}: the panel was watched for four seconds after the column was whole");
                TestContext.WriteLine($"{where}: results {results:0.0} px; the held column whole at frame {wholeAt}, panel {whole:0.0} px;"
                    + $" worst change after it {worst:0.00} px; frames, panel px, opacity:{log}");
                Assert.That(worst, Is.LessThanOrEqualTo(0.05f), $"{where}: from the frame the held column is whole (frame {wholeAt},"
                    + $" panel {whole:0.0} px) the panel does not change: it moved {worst:0.0} px at frame {worstAt}."
                    + $" Frames (number, panel px, held column's opacity):{log}");
            }
            finally
            {
                BattleEndView.SuppressBackdrop = false;
                SpoilsModelStage.SuppressRender = false;
            }
        }

        [TestCase(1600, 900, TestName = "16:9 UI scale 100%")]
        [TestCase(984, 554, TestName = "16:9 UI scale 162%")]
        public void TheResultsGlassIsThereFromItsFirstFrameWhileTheRowsGrowIn(int width, int height)
        {
            // Lane B504 (owner report build 227): the results' opening used to wait hidden for the party rows that join
            // after the first frame (up to 0.6 s, B461's hold) and then faded the whole panel — background, glass and
            // text together — so the screen looked "mostly transparent until S.Lv stuff is filled in". The brief's rule:
            // the panel's glass and background are fully there from its first frame (the rows may still grow in), and
            // the glass is never clearer than its text.
            using var host = new EditorPanelHost(width, height);
            BattleEndView.SuppressBackdrop = true;
            SpoilsModelStage.SuppressRender = true;
            using var view = new BattleEndView(host.Root, host.Ui);
            try
            {
                typeof(BattleData).GetMethod("Forget", Any)!.Invoke(BattleData.Shared, null);
                var s = StagedLikeTheSelfTest(7, 0, 0, out var end, out var bv);
                end.State = 0x1c; end.GearFull = false;
                view.Staged = end;
                view.StagedView = bv;
                view.StagedGearRecords = MakeRecord(0xb000, 300, 0, true, 0, 0, 0, 4, 2718, 0x8001, 0x8002);
                var text = MakeText(end, bv);
                text.DecodeOverrideForTest = (bytes, _) => System.Text.Encoding.ASCII.GetString(bytes);
                NameStagedItems(text);
                string where = $"{width}x{height}";
                var log = new System.Text.StringBuilder();
                int contentWholeAt = -1, f;
                float firstGlass = -1f;
                for (f = 0; f < 120; f++)
                {
                    // the game lists the rest of the party a few frames after the first (live, 2026-12-17)
                    if (f == 3 || f == 6 || f == 9) AddReserveRow(end, (byte)(1 + f / 3));
                    Frame(host, view, s, text);
                    float glass = view.PanelGlassFadeForTest, content = view.ContentFadeForTest;
                    if (log.Length < 6000) log.Append($" [{f}: glass {glass:0.00}, text {content:0.00}]");
                    if (f == 0) firstGlass = glass;
                    Assert.That(glass, Is.GreaterThanOrEqualTo(0.999f), $"{where}: the panel's glass is fully there from"
                        + $" its first frame (frame {f}: glass {glass:0.00}, text {content:0.00}). Frames:{log}");
                    Assert.That(view.GradientShown, Is.True, $"{where}: the sea-glass gradient is behind the panel from its first frame");
                    Assert.That(BattleEndView.GlassHoldsText(glass, content), Is.True, $"{where}: the glass is never clearer"
                        + $" than its text (frame {f}: glass {glass:0.00}, text {content:0.00}). Frames:{log}");
                    if (contentWholeAt < 0 && content >= 0.999f) contentWholeAt = f;
                }
                Assert.That(firstGlass, Is.GreaterThanOrEqualTo(0.999f), $"{where}: the glass on the panel's first frame");
                Assert.That(contentWholeAt, Is.GreaterThanOrEqualTo(0), $"{where}: the results' text fades in (frames, glass, text):{log}");
                Assert.That(contentWholeAt, Is.LessThanOrEqualTo(24), $"{where}: the text is whole within a short fade of the"
                    + $" first frame (whole at frame {contentWholeAt}); it never waits hidden for the rows to join. Frames:{log}");
                TestContext.WriteLine($"{where}: the text whole at frame {contentWholeAt}, the glass 1.00 from frame 0;"
                    + $" the rows may still grow in. Frames (glass, text):{log}");
            }
            finally
            {
                BattleEndView.SuppressBackdrop = false;
                SpoilsModelStage.SuppressRender = false;
            }
        }

        [Test]
        public void ACloseThatStartsInsideTheOpenFadeDoesNotJumpTheGlassOrTheText()
        {
            // Lane B504 lead review: the results close while the content is still fading in (fast skip, auto battle at
            // x4). The root now sits at 1 during the opening, so the close fade must start from the root's real opacity
            // — starting it from the content's appear value makes the glass (and the drawn text under it) pop darker
            // in one frame. The brief's rule for that frame: neither the glass nor the text fades drops by more than
            // one close-fade step.
            using var host = new EditorPanelHost(1600, 900);
            BattleEndView.SuppressBackdrop = true;
            SpoilsModelStage.SuppressRender = true;
            using var view = new BattleEndView(host.Root, host.Ui);
            try
            {
                typeof(BattleData).GetMethod("Forget", Any)!.Invoke(BattleData.Shared, null);
                var s = StagedLikeTheSelfTest(7, 0, 0, out var end, out var bv);
                end.State = 0x1c; end.GearFull = false;
                view.Staged = end;
                view.StagedView = bv;
                view.StagedGearRecords = MakeRecord(0xb000, 300, 0, true, 0, 0, 0, 4, 2718, 0x8001, 0x8002);
                var text = MakeText(end, bv);
                text.DecodeOverrideForTest = (bytes, _) => System.Text.Encoding.ASCII.GetString(bytes);
                NameStagedItems(text);
                // open, and stop the clock inside the content's fade-in, near the lead's appear 0.3
                int at = -1;
                float appear = 0f, glass = 0f;
                for (int f = 0; f < 60; f++)
                {
                    Frame(host, view, s, text);
                    appear = view.ContentFadeForTest;
                    glass = view.PanelGlassFadeForTest;
                    if (appear >= 0.3f) { at = f; break; }
                }
                Assert.That(at, Is.GreaterThanOrEqualTo(0), "the content fade passes 0.3 within a second of opening");
                Assert.That(glass, Is.GreaterThanOrEqualTo(0.999f), "the glass is whole when the close starts");
                // the close fade only runs over a backdrop this open (Remastered); the editor host runs no capture,
                // so the check marks the backdrop as present, as the live TickBackdrop does
                typeof(BattleEndView).GetField("_hadBackdropThisOpen", Any)!.SetValue(view, true);
                // a closing state arrives mid-open; the next frame must not jump anything darker
                view.NotifyClosingForTest();
                Frame(host, view, s, text);
                // one close-fade step at 60 Hz is dt / FadeSeconds = 1/12 of linear progress; the eased drop from a
                // whole panel is at most 1.5x that (smoothstep's largest slope)
                float oneStep = 1.5f * (1f / 60f) / PcMenuBackdrop.FadeSeconds + 0.01f;
                float glassNow = view.PanelGlassFadeForTest, textNow = view.ContentFadeForTest;
                Assert.That(glass - glassNow, Is.LessThanOrEqualTo(oneStep),
                    $"the glass fades down by at most one close-fade step (was {glass:0.000}, now {glassNow:0.000},"
                    + $" allowed {oneStep:0.000})");
                Assert.That(appear - textNow, Is.LessThanOrEqualTo(oneStep),
                    $"the text fades down by at most one close-fade step (was {appear:0.000}, now {textNow:0.000},"
                    + $" allowed {oneStep:0.000})");
            }
            finally
            {
                BattleEndView.SuppressBackdrop = false;
                SpoilsModelStage.SuppressRender = false;
            }
        }

        [Test]
        public void TheFrameRingIsWrittenOnlyWhileACheckReadsIt()
        {
            // Lane B492 (B461's follow-up 7): the ring cost four stores a tick in every battle's results, and only the
            // live gear-exchange self-test reads it (the panel's frames). Off, a tick does nothing for it.
            using var host = new EditorPanelHost(1600, 900);
            BattleEndView.SuppressBackdrop = true;
            SpoilsModelStage.SuppressRender = true;
            using var view = new BattleEndView(host.Root, host.Ui);
            try
            {
                Assert.That(BattleEndView.LogFrames, Is.False, "off until a check turns it on");
                typeof(BattleData).GetMethod("Forget", Any)!.Invoke(BattleData.Shared, null);
                var s = StagedLikeTheSelfTest(7, 0, 0, out var end, out var bv);
                end.State = 0x1c; end.GearFull = false;
                view.Staged = end;
                view.StagedView = bv;
                view.StagedGearRecords = MakeRecord(0xb000, 300, 0, true, 0, 0, 0, 4, 2718, 0x8001, 0x8002);
                var text = MakeText(end, bv);
                text.DecodeOverrideForTest = (bytes, _) => System.Text.Encoding.ASCII.GetString(bytes);
                NameStagedItems(text);
                Settle(host, view, s, text, 90);
                for (int f = 0; f < 30; f++) view.Tick(1f / 60f);
                Assert.That(view.LoggedFrames, Is.EqualTo(0), "off: the results tick, and nothing is written to the ring");

                BattleEndView.LogFrames = true;
                for (int f = 0; f < 30; f++) view.Tick(1f / 60f);
                Assert.That(view.LoggedFrames, Is.EqualTo(30), "on: one line for every tick");
                var newest = view.LoggedFrame(29);
                Assert.That(newest.panel, Is.EqualTo(view.PanelHeightForTest).Within(0.01f), "the newest line is the last frame's");
                Assert.That(newest.results, Is.EqualTo(1f).Within(0.01f), "with the results whole on screen");
                Assert.That(newest.phase, Is.EqualTo(0f), "and no exchange");
                Assert.That(view.LoggedHeightMoving(29), Is.False, "nothing changes the panel's height once it has settled");

                BattleEndView.LogFrames = false;
                for (int f = 0; f < 30; f++) view.Tick(1f / 60f);
                Assert.That(view.LoggedFrames, Is.EqualTo(30), "off again: the ring stands still");
            }
            finally
            {
                BattleEndView.LogFrames = false;
                BattleEndView.SuppressBackdrop = false;
                SpoilsModelStage.SuppressRender = false;
            }
        }

        [Test]
        public void GlassNeverClearerThanText()
        {
            // Lane B504's brief, as code: a panel's glass may fade in with its text (a short whole-panel fade), but it
            // is never more transparent than the text it holds.
            Assert.That(BattleEndView.GlassHoldsText(1f, 1f), Is.True);
            Assert.That(BattleEndView.GlassHoldsText(1f, 0f), Is.True);
            Assert.That(BattleEndView.GlassHoldsText(0.5f, 0.5f), Is.True, "a whole-panel fade keeps them equal");
            Assert.That(BattleEndView.GlassHoldsText(0.2f, 0.2f), Is.True);
            Assert.That(BattleEndView.GlassHoldsText(0f, 0f), Is.True);
            Assert.That(BattleEndView.GlassHoldsText(0.5f, 0.75f), Is.False, "text ahead of its glass");
            Assert.That(BattleEndView.GlassHoldsText(0f, 0.1f), Is.False);
        }
    }
}
