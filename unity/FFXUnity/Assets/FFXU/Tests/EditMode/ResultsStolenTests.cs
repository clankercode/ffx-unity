// FFXU (lane B430, results-stolen): EditMode tests for the STOLEN section of the battle results. The game pays a
// Steal or Mug into the bag at once, so its own results never list them (lane B402 then skipped such a results as
// empty): the steals are read from the game's own hit records and listed apart from the drops, each with its thief.
// Made-up names, ids and counts only.
#nullable enable
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using FFXU.Api;
using FFXU.Interop;
using FFXU.Runtime;
using FFXU.Runtime.Allocation;
using FFXU.Runtime.Setup;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.Battle;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;
using FontAsset = UnityEngine.TextCore.Text.FontAsset;

namespace FFXU.Tests.EditMode
{
    public sealed class ResultsStolenTests
    {
        private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        /// <summary>`main_mask` bit of the results screen (they run with it set).</summary>
        private const uint ResultsMask = 0x20000;
        private const int Potion = 0x2000, Tonic = 0x2001;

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
                _uiGo = new GameObject("results-stolen-test-ui");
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

        /// <summary>Open results with three party rows: gil won, and the drops by (id, count). No AP, no level-up.</summary>
        private static BattleEnd Results(uint gilWon = 0, uint state = 0x13, params (ushort id, byte count)[] drops)
        {
            var e = new BattleEnd { Open = true, State = state, GilWon = gilWon, GilStep = 1, Ap = new byte[72] };
            for (short c = 0; c < 3; c++) e.Rows.Add(new BattleEndRow { Character = c, Kind = 2, InParty = true });
            byte slot = 0;
            foreach (var (id, count) in drops) e.Items.Add(new ItemStack { Slot = slot++, Id = id, Count = count });
            return e;
        }

        /// <summary>A battle view carrying the steals the native side recorded (thief actor, item, count, gil).</summary>
        private static BattleView StealsView(params (int actor, int item, int count, int gil)[] steals)
        {
            var bv = new BattleView { CharacterCount = 7 };
            for (int c = 0; c < 7; c++) bv.Growth[c] = new GrowthInfo { Ap = 1000, NextAp = 5000, Levels = 20, Spent = 0 };
            for (int i = 0; i < steals.Length; i++)
                bv.Stolen[i] = new BattleView.StolenInfo { Actor = steals[i].actor, Item = steals[i].item, Count = steals[i].count, Gil = steals[i].gil };
            bv.StolenCount = steals.Length;
            return bv;
        }

        /// <summary>A snapshot with the results on and the party's names (member 0 first), as a save holds them.</summary>
        private static Snapshot Snap(BattleEnd end, params string[] names)
        {
            var s = new Snapshot { Save = new Save { Valid = true, Gil = 123456 } };
            s.Menus.MainMask = ResultsMask;
            s.Menus.BattleEnd = end;
            foreach (var name in names) s.Save.Members.Add(new PartyMember { Name = Encoding.ASCII.GetBytes(name) });
            return s;
        }

        /// <summary>A snapshot while a battle runs (no results): the gil and the bag's items by (id, count).</summary>
        private static Snapshot Battle(uint gil, uint update, params (ushort id, byte count)[] items)
        {
            var s = new Snapshot { Save = new Save { Valid = true, Gil = gil } };
            s.Update = update;
            s.World.Battle = true;
            byte slot = 0;
            foreach (var (id, count) in items) s.Save.Items.Add(new ItemStack { Slot = slot++, Id = id, Count = count });
            return s;
        }

        /// <summary>Text source with two item names and plain-ASCII party names (no native library in a test).</summary>
        private static UiText Text()
        {
            var text = new UiText { DecodeOverrideForTest = (bytes, _) => Encoding.ASCII.GetString(bytes) };
            var kernel = (Dictionary<int, string>)typeof(UiText).GetField("_kernel", Any)!.GetValue(text)!;
            kernel[Potion] = "Potion";
            kernel[Tonic] = "Hi-Potion";
            // the many-steals test's kinds (an id without a name here would ask the game, which a test has none of)
            for (int i = 10; i < 22; i++) kernel[Potion + i] = "Potion " + (i - 9);
            return text;
        }

        /// <summary>Renders and ticks until the counts and the animators have settled, laying the panel out each frame.</summary>
        private static void Settle(EditorPanelHost host, BattleEndView view, Snapshot s, UiText text, int frames = 30)
        {
            for (int f = 0; f < frames; f++) { view.Render(s, text); view.Tick(1f / 30f); host.Layout(); }
        }

        private static List<VisualElement> StolenRows(BattleEndView view)
        {
            var rows = view.StolenElement.Query(className: "br-stolen-row").ToList();
            rows.RemoveAll(r => r.resolvedStyle.display == DisplayStyle.None);
            return rows;
        }

        private static string TextOf(VisualElement e, string style) => e.Q<Label>(className: style)?.text ?? "<no label>";

        private static (string thief, string name, string count) RowText(VisualElement row) =>
            (TextOf(row, "br-stolen-thief"), TextOf(row, "br-stolen-name"), TextOf(row, "br-stolen-count"));

        private static bool Shown(VisualElement e) => e.resolvedStyle.display != DisplayStyle.None;

        private static Color Rgb(int r, int g, int b) => new Color(r / 255f, g / 255f, b / 255f);

        [Test]
        public void AStealAloneShowsTheResultsAndNothingAtAllStillSkips()
        {
            // the rule: the owner's flee shape (lane B402) with a steal the bag's own count could not show
            var skip = new EmptyResultsSkip();
            int taps = 0;
            Func<int, bool> tap = _ => { taps++; return true; };
            var full = ((ushort)Potion, (byte)99);
            skip.Observe(Battle(100, 1, full));
            skip.Observe(Battle(100, 2, full));
            Assert.That(skip.Gained, Is.False, "a steal into a stack already at 99 moves nothing the inventory watch sees");
            Assert.That(skip.Step(Results(), 10, 0, tap), Is.True, "without the steal count such a results reads as empty");
            Assert.That(skip.Step(Results(), 10, 1, tap), Is.False, "the recorded steal shows it");
            Assert.That(skip.Step(Results(), 11, 1, tap), Is.False, "and for the rest of the open");
            Assert.That(taps, Is.EqualTo(1), "only the skipped one tapped Confirm");
            Assert.That(EmptyResultsSkip.IsEmpty(Results(), false, 3), Is.False);
            Assert.That(EmptyResultsSkip.IsEmpty(Results(), false, 0), Is.True, "nothing at all is still skipped");

            // through the view, on the game's path (no staged data): the view's steal count reaches the skip
            using var host = new EditorPanelHost(1600, 900);
            BattleEndView.SuppressBackdrop = true;
            SpoilsModelStage.SuppressRender = true;
            using var view = new BattleEndView(host.Root, host.Ui);
            try
            {
                view.SkipEmpty = new EmptyResultsSkip();
                var live = BattleData.Shared.View;
                int hadCount = live.StolenCount;
                var hadFirst = live.Stolen[0];
                var s = Snap(Results());
                var text = Text();
                try
                {
                    live.StolenCount = 0;
                    view.Render(s, text);
                    Assert.That(view.Open, Is.False, "nothing at all stays hidden");

                    live.Stolen[0] = new BattleView.StolenInfo { Actor = 0, Item = Potion, Count = 1 };
                    live.StolenCount = 1;
                    view.Render(s, text);
                    Assert.That(view.Open, Is.True, "a steal alone shows the results");
                    Assert.That(view.SkipEmpty.Skipping, Is.False);
                    Settle(host, view, s, text);
                    Assert.That(view.StolenRowsShown, Is.EqualTo(1), "with only the STOLEN band filled");
                    Assert.That(StolenRows(view).Count, Is.EqualTo(1));
                    Assert.That(view.StolenText, Is.EqualTo("0:0x2000 x1"));
                }
                finally
                {
                    live.StolenCount = hadCount;
                    live.Stolen[0] = hadFirst;
                    var shut = Results();
                    shut.Open = false;
                    view.Render(Snap(shut), text);
                }
            }
            finally
            {
                BattleEndView.SuppressBackdrop = false;
                SpoilsModelStage.SuppressRender = false;
            }
        }

        [Test]
        public void AStealIntoAFullBagIsKeptWithItsCountAndAMugWithItsGil()
        {
            // what ffxu_battle_stolen writes: u8 thief actor, u8 count, u16 item, u32 gil, little-endian
            byte[] bytes =
            {
                1, 99, 0x01, 0x20, 0, 0, 0, 0,    // actor 1 stole a 99th Hi-Potion
                1, 0, 0, 0, 0xe2, 0x04, 0, 0,     // actor 1 mugged 1,250 gil
                4, 3, 0x00, 0x20, 0, 0, 0, 0,     // actor 4 stole 3 Potions
            };
            var view = new BattleView();
            Assert.That(FfxGame.StolenRecord, Is.EqualTo(8), "the record size the native side writes");
            Assert.That(BattleData.ReadStolen(3, bytes, view), Is.EqualTo(3));
            Assert.That((view.Stolen[0].Actor, view.Stolen[0].Item, view.Stolen[0].Count, view.Stolen[0].Gil), Is.EqualTo((1, Tonic, 99, 0)));
            Assert.That(view.Stolen[0].IsGil, Is.False);
            Assert.That((view.Stolen[1].Actor, view.Stolen[1].Item, view.Stolen[1].Count, view.Stolen[1].Gil), Is.EqualTo((1, 0, 0, 1250)));
            Assert.That(view.Stolen[1].IsGil, Is.True);
            Assert.That((view.Stolen[2].Actor, view.Stolen[2].Item, view.Stolen[2].Count, view.Stolen[2].Gil), Is.EqualTo((4, Potion, 3, 0)));
            // no more than the band keeps are copied, and a library without the steals answers 0
            Assert.That(BattleData.ReadStolen(999, new byte[8 * 40], view), Is.EqualTo(BattleView.MaxStolen));
            Assert.That(BattleData.ReadStolen(0, bytes, view), Is.EqualTo(0));
            Assert.That(BattleData.ReadStolen(-1, bytes, view), Is.EqualTo(0));
            Assert.That(FfxGame.StolenMost, Is.EqualTo(BattleView.MaxStolen), "both sides keep the same most");

            // and the results list the 99th one: what the old inventory watch could not see
            using var host = new EditorPanelHost(1600, 900);
            BattleEndView.SuppressBackdrop = true;
            SpoilsModelStage.SuppressRender = true;
            using var results = new BattleEndView(host.Root, host.Ui);
            try
            {
                var bv = StealsView((1, Tonic, 99, 0));
                bv.StolenCount = BattleData.ReadStolen(1, bytes, bv);
                var s = Snap(Results(), "Tidus", "Yuna", "Auron");
                results.Staged = Results();
                results.StagedView = bv;
                Settle(host, results, s, Text());
                var rows = StolenRows(results);
                Assert.That(rows.Count, Is.EqualTo(1));
                Assert.That(RowText(rows[0]), Is.EqualTo(("Yuna", "Hi-Potion", "×99")));
            }
            finally
            {
                BattleEndView.SuppressBackdrop = false;
                SpoilsModelStage.SuppressRender = false;
            }
        }

        [Test]
        public void StolenRowsSitApartFromTheDrops()
        {
            using var host = new EditorPanelHost(1600, 900);
            BattleEndView.SuppressBackdrop = true;
            SpoilsModelStage.SuppressRender = true;
            using var view = new BattleEndView(host.Root, host.Ui);
            try
            {
                // no battler names from another test: the party's own names stand in
                typeof(BattleData).GetMethod("Forget", Any)!.Invoke(BattleData.Shared, null);
                // a won battle: a drop, gil won, and two steals of one item by two thieves
                var end = Results(gilWon: 500, state: 0x1c, drops: (Potion, 2));
                var s = Snap(end, "Tidus", "Yuna", "Auron");
                var text = Text();
                view.Staged = end;
                view.StagedView = StealsView((0, Tonic, 3, 0), (2, Tonic, 1, 0));
                Settle(host, view, s, text);

                var band = view.StolenElement;
                Assert.That(Shown(band), Is.True, "the STOLEN band shows");
                Assert.That(band.worldBound.height, Is.GreaterThan(40f), "and is laid out");
                Assert.That(TextOf(band, "br-stolen-head"), Is.EqualTo("Stolen"), "under its own heading");

                var rows = StolenRows(view);
                Assert.That(rows.Count, Is.EqualTo(2), "one row per thief and item");
                Assert.That(RowText(rows[0]), Is.EqualTo(("Tidus", "Hi-Potion", "×3")), "the thief, the item, the count");
                Assert.That(RowText(rows[1]), Is.EqualTo(("Auron", "Hi-Potion", "×1")), "the row names the actor that stole");
                Assert.That(rows.TrueForAll(r => r.Q<VisualElement>(className: "br-stolen-mark") != null), Is.True, "every row carries the stolen mark");
                Assert.That(TextOf(band, "br-stolen-more"), Is.EqualTo(""), "nothing left out");

                // apart from the drops: its own card of the spoils row (lane B461: no band across the panel), never in
                // the items column or the gear column
                Assert.That(view.ItemsColumn.Contains(band), Is.False);
                Assert.That(view.GearColumn.Contains(band), Is.False);
                Assert.That(view.ItemsColumn.Contains(rows[0]), Is.False);
                var spoils = view.SpoilsElement.worldBound;
                Assert.That(Inside(band.worldBound, spoils), "a card inside the spoils row");
                Assert.That(band.worldBound.width, Is.LessThan(view.PanelElement.worldBound.width * 0.4f), "a card, not a band across the panel");
                Assert.That(band.worldBound.xMin, Is.GreaterThanOrEqualTo(view.ItemsColumn.worldBound.xMax - 0.5f), "after the items");
                Assert.That(band.worldBound.xMax, Is.LessThanOrEqualTo(view.GearColumn.worldBound.xMin + 0.5f), "before the equipment won");
                Assert.That(view.HintElement.worldBound.yMin, Is.GreaterThanOrEqualTo(spoils.yMax - 0.5f), "the hint row is below the spoils");

                // the drop stays a drop: the items column lists it alone, with its own name and count
                var drop = view.ItemRowElement(0);
                Assert.That(drop, Is.Not.Null);
                Assert.That((TextOf(drop!, "br-item-name"), TextOf(drop!, "br-item-count")), Is.EqualTo(("Potion", "×2")));
                Assert.That(view.ItemRowElement(1) is { } second && Shown(second), Is.False, "the steals are not listed as drops");
                Assert.That(view.SpoilModelCount, Is.EqualTo(0), "a steal feeds nothing to the 3D spoil tray");
                Assert.That(view.StolenText, Is.EqualTo("0:0x2001 x3 | 2:0x2001 x1"));
            }
            finally
            {
                BattleEndView.SuppressBackdrop = false;
                SpoilsModelStage.SuppressRender = false;
            }
        }

        /// <summary>Lane B526 (owner 2026-12-17): with stolen items AND equipment drops, the spoils are three columns:
        /// 1) Gil over item drops, 2) Stolen, 3) Equipment won — wide enough that the longest made-up item, gear and
        /// character names are not elided (gear may go two-line, as its rows already allow).</summary>
        [TestCase(1600, 900, TestName = "16:9")]
        [TestCase(2738, 1338, TestName = "owner 2738x1338")]
        public void StolenAndGearDropsStackGilOverItemsAndNothingIsElided(int width, int height)
        {
            using var host = new EditorPanelHost(width, height);
            BattleEndView.SuppressBackdrop = true;
            SpoilsModelStage.SuppressRender = true;
            using var view = new BattleEndView(host.Root, host.Ui);
            try
            {
                typeof(BattleData).GetMethod("Forget", Any)!.Invoke(BattleData.Shared, null);
                const string longItem = "Supreme Elixir of the Farplane Dawn Chorus";
                const string longGear = "Detector Ultra Longname Guardian Spear of Kimahri";
                const string longThief = "Kimahri Ronso The Longnamed";
                var text = Text();
                var kernel = (Dictionary<int, string>)typeof(UiText).GetField("_kernel", Any)!.GetValue(text)!;
                kernel[Potion] = longItem;
                kernel[Tonic] = longItem;
                var end = Results(gilWon: 500, state: 0x13, drops: (Potion, 2));
                end.GearSpoils.Add(new GearSpoil { Used = true, Id = 0x7000, NameId = 100, Character = 6 });
                var gear = (Dictionary<long, string>)typeof(UiText).GetField("_gear", Any)!.GetValue(text)!;
                gear[FfxGame.GearRecord(end.GearSpoils[0])] = longGear;
                var s = Snap(end, longThief, "Yuna", "Auron");
                view.Staged = end;
                view.StagedView = StealsView((0, Tonic, 3, 0));
                view.StagedGearRecords = new byte[24];
                // one won-gear record (id 0x7000, name 100, chr 6) so the row parts read dots/value
                view.StagedGearRecords[0] = 0x00; view.StagedGearRecords[1] = 0x70;
                view.StagedGearRecords[2] = 100; view.StagedGearRecords[4] = 6; view.StagedGearRecords[9] = 4;
                Settle(host, view, s, text);
                string where = $"{width}x{height}";
                Assert.That(view.SpoilsFit, Is.True, $"{where}: {view.SpoilsFitReport}");
                // column 1 stacks: Gil above Items, both left of Stolen; Equipment won is its own wide column
                var gil = view.GilSectionElement.worldBound;
                var items = view.ItemsColumn.worldBound;
                var stolen = view.StolenElement.worldBound;
                var gearCol = view.GearColumn.worldBound;
                Assert.That(gil.yMax, Is.LessThanOrEqualTo(items.yMin + 1f), $"{where}: Gil sits over Items (stacked column 1), gil {gil} items {items}");
                Assert.That(Math.Abs(gil.xMin - items.xMin), Is.LessThan(2f), $"{where}: Gil and Items share column 1");
                Assert.That(items.xMax, Is.LessThanOrEqualTo(stolen.xMin + 0.5f), $"{where}: Stolen is column 2");
                Assert.That(stolen.xMax, Is.LessThanOrEqualTo(gearCol.xMin + 0.5f), $"{where}: Equipment won is column 3");
                Assert.That(gearCol.width, Is.GreaterThanOrEqualTo(300f), $"{where}: Equipment won is wide enough ({gearCol.width:0})");
                Assert.That(stolen.width, Is.GreaterThanOrEqualTo(260f), $"{where}: Stolen is wide enough ({stolen.width:0})");
                // nothing elided: texts whole, and the gear name either fits its row or the row went two-line
                var drop = view.ItemRowElement(0)!;
                Assert.That(TextOf(drop, "br-item-name"), Is.EqualTo(longItem), where);
                var srow = StolenRows(view)[0];
                Assert.That(RowText(srow), Is.EqualTo((longThief, longItem, "×3")), where);
                var probe = view.GearColumn.Q<Label>(className: "br-gear-probe");
                Assert.That(probe, Is.Not.Null, $"{where}: gear probe present");
                Assert.That(probe!.text, Is.EqualTo(longGear), where);
                var gearName = view.GearColumn.Q<Label>(className: "ui-copy");
                Assert.That(gearName, Is.Not.Null, where);
                bool fitsOneLine = probe.layout.width <= gearName!.layout.width + 1f;
                Assert.That(fitsOneLine || view.GearRowTwoLine(0), Is.True,
                    $"{where}: gear name needs {probe.layout.width:0} in {gearName.layout.width:0}, two-line={view.GearRowTwoLine(0)}");
            }
            finally { BattleEndView.SuppressBackdrop = false; SpoilsModelStage.SuppressRender = false; }
        }

        [Test]
        public void MugGilStaysApartFromTheGilWon()
        {
            using var host = new EditorPanelHost(1600, 900);
            BattleEndView.SuppressBackdrop = true;
            SpoilsModelStage.SuppressRender = true;
            using var view = new BattleEndView(host.Root, host.Ui);
            try
            {
                typeof(BattleData).GetMethod("Forget", Any)!.Invoke(BattleData.Shared, null);
                // 500 gil won by the battle, 1,250 mugged in it by the third actor
                var end = Results(gilWon: 500, state: 0x1c);
                var s = Snap(end, "Tidus", "Yuna", "Auron");
                var text = Text();
                view.Staged = end;
                view.StagedView = StealsView((2, 0, 0, 1250));
                Settle(host, view, s, text);

                var rows = StolenRows(view);
                Assert.That(rows.Count, Is.EqualTo(1));
                Assert.That(RowText(rows[0]), Is.EqualTo(("Auron", "1,250 gil", "")), "the mug: the thief and the gil, no count");
                Assert.That(rows[0].Q<VisualElement>(className: "br-stolen-mark"), Is.Not.Null, "marked as stolen, not won");

                // the gil won is still the battle's own: the mugged gil was never added to it
                var won = view.GilSectionElement.Q<Label>(className: "br-amount-dim");
                Assert.That(won, Is.Not.Null);
                Assert.That(won!.text, Is.EqualTo("+500 gil"), "the gil section counts the battle's gil only");
                Assert.That(end.GilWon, Is.EqualTo(500u));
            }
            finally
            {
                BattleEndView.SuppressBackdrop = false;
                SpoilsModelStage.SuppressRender = false;
            }
        }

        [Test]
        public void StealsAddUpPerThiefAndItemAndTheGilComesLast()
        {
            using var host = new EditorPanelHost(1600, 900);
            BattleEndView.SuppressBackdrop = true;
            SpoilsModelStage.SuppressRender = true;
            using var view = new BattleEndView(host.Root, host.Ui);
            try
            {
                typeof(BattleData).GetMethod("Forget", Any)!.Invoke(BattleData.Shared, null);
                // taken in this order: a mug, two steals of one item, another item, a second mug
                var end = Results();
                var s = Snap(end, "Tidus", "Yuna", "Auron", "Wakka");
                var text = Text();
                view.Staged = end;
                view.StagedView = StealsView((0, 0, 0, 200), (0, Tonic, 1, 0), (3, Potion, 2, 0), (0, Tonic, 2, 0), (0, 0, 0, 50));
                Settle(host, view, s, text);

                var rows = StolenRows(view);
                Assert.That(rows.Count, Is.EqualTo(3), "one row per thief and item, one per thief's gil");
                Assert.That(RowText(rows[0]), Is.EqualTo(("Tidus", "Hi-Potion", "×3")), "the same thief's steals of one item add up");
                Assert.That(RowText(rows[1]), Is.EqualTo(("Wakka", "Potion", "×2")));
                Assert.That(RowText(rows[2]), Is.EqualTo(("Tidus", "250 gil", "")), "the mugs add up, and come after the items");
                Assert.That(view.StolenText, Is.EqualTo("0:0x2001 x3 | 3:0x2000 x2 | 0:250 gil"));
            }
            finally
            {
                BattleEndView.SuppressBackdrop = false;
                SpoilsModelStage.SuppressRender = false;
            }
        }

        [TestCase(1882, 1059, TestName = "16:9 UI scale 85%")]
        [TestCase(1067, 600, TestName = "16:9 UI scale 150%")]
        public void ManyStealsKeepTheHintRowAndCountTheRestUp(int width, int height)
        {
            using var host = new EditorPanelHost(width, height);
            BattleEndView.SuppressBackdrop = true;
            SpoilsModelStage.SuppressRender = true;
            using var view = new BattleEndView(host.Root, host.Ui);
            try
            {
                typeof(BattleData).GetMethod("Forget", Any)!.Invoke(BattleData.Shared, null);
                // twelve different steals with a drop of each kind: more lines than the band lists
                var end = Results(900, 0x1c, (Potion, 1));
                var s = Snap(end, "Tidus", "Yuna", "Auron");
                var text = Text();
                view.Staged = end;
                var steals = new (int, int, int, int)[12];
                for (int i = 0; i < steals.Length; i++) steals[i] = (i % 3, Potion + 10 + i, 1, 0);
                view.StagedView = StealsView(steals);
                Settle(host, view, s, text);

                var band = view.StolenElement;
                Assert.That(Shown(band), Is.True);
                int shown = view.StolenRowsShown;
                Assert.That(shown, Is.GreaterThanOrEqualTo(1), "at least one steal is listed");
                Assert.That(shown, Is.LessThanOrEqualTo(BattleEndView.MaxStolenRows));
                Assert.That(StolenRows(view).Count, Is.EqualTo(shown));
                Assert.That(TextOf(band, "br-stolen-more"), Is.EqualTo("+" + (steals.Length - shown) + " more"), "the rest are counted up in the heading");
                // the card has its room inside the spoils row: the hint row and the panel's end stay put
                Assert.That(band.worldBound.yMax, Is.LessThanOrEqualTo(view.SpoilsElement.worldBound.yMax + 0.5f), $"{width}x{height}: inside the spoils");
                Assert.That(view.HintElement.worldBound.yMax, Is.LessThanOrEqualTo(view.PanelElement.worldBound.yMax + 0.5f), $"{width}x{height}: the hint row is inside the panel");
                Assert.That(view.HintElement.worldBound.height, Is.GreaterThan(20f), "and not crushed");
                Assert.That(view.SpoilsElement.worldBound.height, Is.GreaterThanOrEqualTo(100f), "the spoils keep their room");
            }
            finally
            {
                BattleEndView.SuppressBackdrop = false;
                SpoilsModelStage.SuppressRender = false;
            }
        }

        [Test]
        public void WithoutStealsTheBandStaysClosed()
        {
            using var host = new EditorPanelHost(1600, 900);
            BattleEndView.SuppressBackdrop = true;
            SpoilsModelStage.SuppressRender = true;
            using var view = new BattleEndView(host.Root, host.Ui);
            try
            {
                // drops and gil only: nothing was stolen
                var end = Results(gilWon: 300, state: 0x1c, (Potion, 1));
                var s = Snap(end, "Tidus");
                var text = Text();
                view.Staged = end;
                view.StagedView = StealsView();
                Settle(host, view, s, text);
                Assert.That(view.StolenRowsShown, Is.EqualTo(0));
                Assert.That(Shown(view.StolenElement), Is.False, "no steals, no band");
                Assert.That(view.StolenText, Is.EqualTo(""));
                Assert.That(StolenRows(view), Is.Empty);
                int drops = 0;
                for (int i = 0; i < view.ItemRowCount; i++) if (Shown(view.ItemRowElement(i))) drops++;
                Assert.That(drops, Is.EqualTo(1), "the drop is where it was");
            }
            finally
            {
                BattleEndView.SuppressBackdrop = false;
                SpoilsModelStage.SuppressRender = false;
            }
        }

        [TestCase(1600, 900, false)]
        [TestCase(1600, 900, true)]
        [TestCase(1067, 600, false)]
        [TestCase(1067, 600, true)]
        [TestCase(984, 554, true)]
        public void TheStolenCardIsOneCardOfTheResultsGridWithOneThiefOrThree(int width, int height, bool classic)
        {
            // Lane B461 (the owner: the stolen section "is much too wide; it should integrate nicely with the existing
            // design"): a census of the results' layout with one thief and with three, at three sizes and in both looks.
            // The stolen goods are a card of the spoils row, between the items and the equipment won, never a band
            // across the panel; every row names its thief under its item, whole inside the card.
            using var host = new EditorPanelHost(width, height);
            BattleEndView.SuppressBackdrop = true;
            SpoilsModelStage.SuppressRender = true;
            using var view = new BattleEndView(host.Root, host.Ui);
            bool wasClassic = FFXU.Runtime.Looks.LiveLook.Classic;
            try
            {
                typeof(BattleData).GetMethod("Forget", Any)!.Invoke(BattleData.Shared, null);
                FFXU.Runtime.Looks.LiveLook.Set(classic, "ResultsStolenTests");
                var end = Results(gilWon: 200, state: 0x1c, (Potion, 1));
                var s = Snap(end, "Tidus", "Yuna", "Rikku");
                var text = Text();
                view.Staged = end;
                var cases = new[]
                {
                    (Steals: StealsView((0, Tonic, 2, 0)), Rows: 1),
                    (Steals: StealsView((0, Tonic, 2, 0), (1, Potion, 1, 0), (2, 0, 0, 120)), Rows: 3),
                };
                foreach (var c in cases)
                {
                    view.StagedView = c.Steals;
                    Settle(host, view, s, text);
                    string where = $"{width}x{height} {(classic ? "Classic" : "Remastered")}, {c.Rows} thief rows";
                    var card = view.StolenElement.worldBound;
                    var spoils = view.SpoilsElement.worldBound;
                    var panel = view.PanelElement.worldBound;
                    Assert.That(view.ClassicLookActive, Is.EqualTo(classic), where);
                    Assert.That(view.StolenRowsShown, Is.EqualTo(c.Rows), $"{where}: every steal has its row");
                    Assert.That(Inside(card, spoils), $"{where}: the card {card} is inside the spoils row {spoils}");
                    Assert.That(card.width, Is.LessThan(panel.width * 0.4f), $"{where}: a card ({card.width:0} px), not a band across the panel ({panel.width:0} px)");
                    Assert.That(card.xMin, Is.GreaterThanOrEqualTo(view.ItemsColumn.worldBound.xMax - 0.5f), $"{where}: after the items");
                    Assert.That(card.xMax, Is.LessThanOrEqualTo(view.GearColumn.worldBound.xMin + 0.5f), $"{where}: before the equipment won");
                    var rows = StolenRows(view);
                    Assert.That(rows.Count, Is.EqualTo(c.Rows), where);
                    for (int i = 0; i < rows.Count; i++)
                    {
                        var row = rows[i].worldBound;
                        var item = rows[i].Q<Label>(className: "br-stolen-name")!.worldBound;
                        var countLabel = rows[i].Q<Label>(className: "br-stolen-count")!;
                        var count = countLabel.worldBound;
                        var thief = rows[i].Q<Label>(className: "br-stolen-thief")!.worldBound;
                        Assert.That(row.yMax, Is.LessThanOrEqualTo(card.yMax + 0.5f), $"{where}: row {i} ends inside the card");
                        Assert.That(item.xMax, Is.LessThanOrEqualTo(card.xMax + 0.5f), $"{where}: row {i}'s name is inside the card");
                        // a gil steal has no count: its name is "N gil"
                        if (countLabel.text.Length > 0)
                            Assert.That(item.xMax, Is.LessThanOrEqualTo(count.xMin + 0.5f), $"{where}: row {i}'s name ends before its count");
                        Assert.That(count.xMax, Is.LessThanOrEqualTo(card.xMax + 0.5f), $"{where}: row {i}'s count is inside the card");
                        Assert.That(thief.yMin, Is.GreaterThanOrEqualTo(item.yMax - 0.5f), $"{where}: row {i}'s thief is named under the item");
                    }
                }
            }
            finally
            {
                FFXU.Runtime.Looks.LiveLook.Set(wasClassic, "ResultsStolenTests");
                BattleEndView.SuppressBackdrop = false;
                SpoilsModelStage.SuppressRender = false;
            }
        }

        [Test]
        public void BothLooksDrawTheStolenCardInThePanelsOwnColours()
        {
            using var host = new EditorPanelHost(1600, 900);
            BattleEndView.SuppressBackdrop = true;
            SpoilsModelStage.SuppressRender = true;
            using var view = new BattleEndView(host.Root, host.Ui);
            bool wasClassic = FFXU.Runtime.Looks.LiveLook.Classic;
            try
            {
                typeof(BattleData).GetMethod("Forget", Any)!.Invoke(BattleData.Shared, null);
                var end = Results(gilWon: 200, state: 0x1c, (Potion, 1));
                var s = Snap(end, "Tidus", "Yuna");
                var text = Text();
                view.Staged = end;
                view.StagedView = StealsView((0, Tonic, 2, 0), (1, 0, 0, 40));
                var sand = Rgb(0xf3, 0xc7, 0x87);   // the warm note of a warning or a drop
                var teal = Rgb(0x84, 0xc8, 0xba);   // a section's own colour

                FFXU.Runtime.Looks.LiveLook.Set(false, "ResultsStolenTests");
                Settle(host, view, s, text);
                Assert.That(view.ClassicLookActive, Is.False);
                var remHead = view.StolenElement.Q<Label>(className: "br-stolen-head")!.resolvedStyle.color;
                var remQuiet = QuietColumn(view);
                Color remQuietTitle = remQuiet.Q<Label>(className: "br-col-title")!.resolvedStyle.color;
                Color remQuietBox = remQuiet.resolvedStyle.backgroundColor;
                var remBox = view.StolenElement.resolvedStyle.backgroundColor;
                var remMark = view.StolenElement.Q(className: "br-stolen-mark").resolvedStyle.backgroundColor;
                Assert.That(StolenRows(view).Count, Is.EqualTo(2));
                Assert.That(RowText(StolenRows(view)[0]), Is.EqualTo(("Tidus", "Hi-Potion", "×2")));
                Assert.That(view.StolenElement.worldBound.height, Is.GreaterThan(40f));

                FFXU.Runtime.Looks.LiveLook.Set(true, "ResultsStolenTests");
                Settle(host, view, s, text);
                Assert.That(view.ClassicLookActive, Is.True);
                var claHead = view.StolenElement.Q<Label>(className: "br-stolen-head")!.resolvedStyle.color;
                var claQuiet = QuietColumn(view);
                Color claQuietTitle = claQuiet.Q<Label>(className: "br-col-title")!.resolvedStyle.color;
                Color claQuietBox = claQuiet.resolvedStyle.backgroundColor;
                var claBox = view.StolenElement.resolvedStyle.backgroundColor;
                var claMark = view.StolenElement.Q(className: "br-stolen-mark").resolvedStyle.backgroundColor;
                Assert.That(StolenRows(view).Count, Is.EqualTo(2), "Classic lists the steals too");
                Assert.That(RowText(StolenRows(view)[1]), Is.EqualTo(("Yuna", "40 gil", "")));
                Assert.That(view.StolenElement.worldBound.height, Is.GreaterThan(40f));

                static bool Near(Color a, Color b) => Math.Abs(a.r - b.r) < 0.01f && Math.Abs(a.g - b.g) < 0.01f && Math.Abs(a.b - b.b) < 0.01f;
                Assert.That(Near(remMark, Rgb(0xc6, 0x92, 0xff)), "Remastered: the violet stolen mark");
                Assert.That(Near(claMark, Rgb(0xcd, 0xb9, 0xff)), "Classic: its lavender mark");
                foreach (var c in new[] { remMark, claMark })
                {
                    Assert.That(Near(c, sand), Is.False, "never the sand of a drop or a warning");
                    Assert.That(Near(c, teal), Is.False, "never a section's teal");
                }
                // lane B461 (the owner: the stolen section fought the panel's design): the card wears the panel's own
                // column chrome and title colour. The equipment won is the active section while the cursor is on it,
                // and an active title is gold: the card takes a quiet column's, for it is no section to move into
                static VisualElement QuietColumn(BattleEndView v)
                {
                    foreach (var l in v.PanelElement.Query<Label>(className: "br-col-title").ToList())
                        if (!l.ClassListContains("br-col-title-active") && !l.ClassListContains("br-stolen-head")
                            && !(l.parent?.ClassListContains("br-section-active") ?? false))
                            return l.parent;
                    return v.ItemsColumn;
                }
                Assert.That(remHead, Is.EqualTo(remQuietTitle), "Remastered: a quiet column's title colour");
                Assert.That(remBox, Is.EqualTo(remQuietBox), "Remastered: a quiet column's background");
                Assert.That(claHead, Is.EqualTo(claQuietTitle), "Classic: a quiet column's title colour");
                Assert.That(claBox, Is.EqualTo(claQuietBox), "Classic: a quiet column's background");
            }
            finally
            {
                FFXU.Runtime.Looks.LiveLook.Set(wasClassic, "ResultsStolenTests");
                BattleEndView.SuppressBackdrop = false;
                SpoilsModelStage.SuppressRender = false;
            }
        }

        [Test]
        public void ASettledBandAllocatesNothing()
        {
            using var host = new EditorPanelHost(1600, 900);
            BattleEndView.SuppressBackdrop = true;
            SpoilsModelStage.SuppressRender = true;
            using var view = new BattleEndView(host.Root, host.Ui);
            try
            {
                typeof(BattleData).GetMethod("Forget", Any)!.Invoke(BattleData.Shared, null);
                var end = Results(gilWon: 500, state: 0x1c, (Potion, 2));
                var s = Snap(end, "Tidus", "Yuna", "Auron");
                var text = Text();
                view.Staged = end;
                view.StagedView = StealsView((0, Tonic, 3, 0), (2, Tonic, 1, 0), (1, 0, 0, 75));
                Settle(host, view, s, text, frames: 45);

                long bytes = Allocations.LeastBytes(() =>
                {
                    long before = AllocCounter.TotalBytes();
                    for (int f = 0; f < 60; f++) { view.Render(s, text); view.Tick(1f / 60f); }
                    return AllocCounter.Since(before);
                });
                Assert.That(bytes, Is.EqualTo(0L), "steady-state Render+Tick with the STOLEN band shown must allocate 0 bytes/frame");
            }
            finally
            {
                BattleEndView.SuppressBackdrop = false;
                SpoilsModelStage.SuppressRender = false;
            }
        }

        [Test]
        public void TheStealsAreReadWheneverTheNativeSideHasThem()
        {
            // the game is out of its battle state for some updates before it shows the results of a fled or won
            // battle (lane B430 live): the steals follow the native list, not a battle or the results being open
            var view = new BattleView();
            byte[] bytes = { 6, 1, 0x25, 0x20, 0, 0, 0, 0 };
            Assert.That(BattleData.StolenCount(available: true, records: 1, bytes, view), Is.EqualTo(1), "after the battle");
            Assert.That(view.Stolen[0].Actor, Is.EqualTo(6));
            Assert.That(view.Stolen[0].Item, Is.EqualTo(0x2025));
            // nothing read (a library from before the steals, or a battle without one), or no view: nothing is listed
            Assert.That(BattleData.StolenCount(available: true, records: 0, bytes, view), Is.EqualTo(0));
            Assert.That(BattleData.StolenCount(available: false, records: 1, bytes, view), Is.EqualTo(0), "no view");
        }

        [TestCase(1600, 900, TestName = "16:9 UI scale 100%")]
        [TestCase(1067, 600, TestName = "16:9 UI scale 150%")]
        public void ALongItemNameGivesWayAndKeepsItsCountInsideTheRow(int width, int height)
        {
            using var host = new EditorPanelHost(width, height);
            BattleEndView.SuppressBackdrop = true;
            SpoilsModelStage.SuppressRender = true;
            using var view = new BattleEndView(host.Root, host.Ui);
            try
            {
                typeof(BattleData).GetMethod("Forget", Any)!.Invoke(BattleData.Shared, null);
                // an item name far past the room the row has for it, and a thief name past the thief's column
                string longName = string.Concat(System.Linq.Enumerable.Repeat("Supreme Gem of the ", 8));
                var text = Text();
                var kernel = (Dictionary<int, string>)typeof(UiText).GetField("_kernel", Any)!.GetValue(text)!;
                kernel[Tonic] = longName;
                var end = Results(gilWon: 500, state: 0x1c, (Potion, 2));
                var s = Snap(end, "Tidus Tidus Tidus", "Yuna", "Auron");
                view.Staged = end;
                view.StagedView = StealsView((0, Tonic, 99, 0));
                Settle(host, view, s, text);

                string where = $"{width}x{height}";
                var row = StolenRows(view)[0];
                var thief = row.Q<Label>(className: "br-stolen-thief")!;
                var name = row.Q<Label>(className: "br-stolen-name")!;
                var count = row.Q<Label>(className: "br-stolen-count")!;
                Assert.That(name.text, Is.EqualTo(longName), "the name is kept whole in the model");
                Assert.That(name.resolvedStyle.whiteSpace, Is.EqualTo(WhiteSpace.NoWrap), "on one line: what does not fit is cut, never wrapped");
                Assert.That(count.text, Is.EqualTo("×99"));
                Rect r = row.worldBound;
                Assert.That(name.worldBound.xMax, Is.LessThanOrEqualTo(count.worldBound.xMin + 0.5f), $"{where}: the name ends before the count");
                Assert.That(count.worldBound.xMax, Is.LessThanOrEqualTo(r.xMax - row.resolvedStyle.paddingRight + 0.5f), $"{where}: the count ends inside the row");
                Assert.That(count.worldBound.xMax, Is.LessThanOrEqualTo(view.StolenElement.worldBound.xMax + 0.5f), $"{where}: nothing of the count is cut off by the band");
                Assert.That(thief.worldBound.width, Is.LessThanOrEqualTo(200f), $"{where}: the thief's line does not grow for a long name");
                Assert.That(thief.worldBound.yMin, Is.GreaterThanOrEqualTo(name.worldBound.yMax - 0.5f), $"{where}: the thief is named under the item's line");
                Rect longName_ = name.worldBound, longCount = count.worldBound;

                // the same row with a name that fits. The row's labels change with the steals, so a second steal
                // (a mug by another thief) refreshes them; the first row keeps its count, so its room is comparable
                kernel[Tonic] = "Hi-Potion";
                view.StagedView = StealsView((0, Tonic, 99, 0), (1, 0, 0, 40));
                Settle(host, view, s, text);
                var shortRow = StolenRows(view)[0];
                var shortName = shortRow.Q<Label>(className: "br-stolen-name")!;
                var shortCount = shortRow.Q<Label>(className: "br-stolen-count")!;
                Assert.That(RowText(shortRow), Is.EqualTo(("Tidus Tidus Tidus", "Hi-Potion", "×99")));
                Assert.That(Math.Abs(shortName.worldBound.xMin - longName_.xMin), Is.LessThan(0.5f), $"{where}: the name starts where it started");
                Assert.That(Math.Abs(shortName.worldBound.xMax - longName_.xMax), Is.LessThan(0.5f), $"{where}: the name's room is the same with a long name");
                Assert.That(Math.Abs(shortCount.worldBound.xMin - longCount.xMin), Is.LessThan(0.5f), $"{where}: the count does not move for a long name");
                Assert.That(Math.Abs(shortCount.worldBound.width - longCount.width), Is.LessThan(0.5f), $"{where}: the count is not squeezed by a long name");
            }
            finally
            {
                BattleEndView.SuppressBackdrop = false;
                SpoilsModelStage.SuppressRender = false;
            }
        }

        [Test]
        public void TheBandFitsBothLooksAtEveryUiScaleAndAspect()
        {
            // the results panel's own size at each UI scale: of a 1080p 16:9 window, and of a 4:3 one (lane B51 keeps
            // the width), as the game's UI scale test sizes go (1600x900 is 16:9 at 100%)
            var sizes = new (int w, int h, string name)[]
            {
                (1882, 1059, "16:9 85%"), (1600, 900, "16:9 100%"), (1067, 600, "16:9 150%"),
                (1882, 1412, "4:3 85%"), (1600, 1200, "4:3 100%"), (1067, 800, "4:3 150%"),
            };
            bool wasClassic = FFXU.Runtime.Looks.LiveLook.Classic;
            try
            {
                foreach (bool classic in new[] { false, true })
                foreach (var (w, h, scale) in sizes)
                foreach (bool stealOnly in new[] { false, true })
                {
                    string where = $"{(classic ? "Classic" : "Remastered")} {scale} {w}x{h} {(stealOnly ? "steals only" : "with a drop and gil")}";
                    using var host = new EditorPanelHost(w, h);
                    BattleEndView.SuppressBackdrop = true;
                    SpoilsModelStage.SuppressRender = true;
                    using var view = new BattleEndView(host.Root, host.Ui);
                    try
                    {
                        typeof(BattleData).GetMethod("Forget", Any)!.Invoke(BattleData.Shared, null);
                        FFXU.Runtime.Looks.LiveLook.Set(classic, "ResultsStolenTests");
                        view.SkipEmpty = new EmptyResultsSkip();
                        // four thieves, five kinds of item (one taken 99 of), two mugs: seven rows; a drop and gil won
                        // unless the steals are all the battle gave
                        var end = stealOnly ? Results() : Results(500, 0x1c, (Potion, 2));
                        var s = Snap(end, "Tidus", "Yuna", "Auron", "Wakka");
                        view.Staged = end;
                        view.StagedView = StealsView((0, Tonic, 3, 0), (1, Potion, 99, 0), (1, Potion + 11, 1, 0), (2, Tonic, 1, 0),
                            (3, Potion + 12, 2, 0), (2, 0, 0, 1250), (0, 0, 0, 40));
                        Settle(host, view, s, Text());

                        Assert.That(view.Open, Is.True, $"{where}: the results show");
                        Assert.That(view.ClassicLookActive, Is.EqualTo(classic), where);
                        var band = view.StolenElement;
                        Assert.That(Shown(band), Is.True, $"{where}: the band shows");
                        int shown = view.StolenRowsShown;
                        var rows = StolenRows(view);
                        Assert.That(shown, Is.GreaterThanOrEqualTo(1), $"{where}: at least one row");
                        Assert.That(shown, Is.LessThanOrEqualTo(BattleEndView.MaxStolenRows), where);
                        Assert.That(rows.Count, Is.EqualTo(shown), where);
                        Assert.That(TextOf(band, "br-stolen-more"), Is.EqualTo(shown < 7 ? "+" + (7 - shown) + " more" : ""), $"{where}: the rest are counted up");
                        Assert.That(RowText(rows[0]), Is.EqualTo(("Tidus", "Hi-Potion", "×3")), $"{where}: items first");
                        Assert.That(RowText(rows[1]), Is.EqualTo(("Yuna", "Potion", "×99")), $"{where}: a 99 count");
                        if (shown == 7) Assert.That(RowText(rows[6]), Is.EqualTo(("Tidus", "40 gil", "")), $"{where}: the gil comes last");

                        // the band takes its room below the spoils and above the hint row, whole, inside the panel
                        var panel = view.PanelElement.worldBound;
                        var hint = view.HintElement.worldBound;
                        var box = band.worldBound;
                        Assert.That(box.yMin, Is.GreaterThanOrEqualTo(view.SpoilsElement.worldBound.yMin - 0.5f), $"{where}: inside the spoils row");
                        Assert.That(box.yMax, Is.LessThanOrEqualTo(view.SpoilsElement.worldBound.yMax + 0.5f), $"{where}: inside the spoils row");
                        Assert.That(box.width, Is.LessThan(panel.width * 0.4f), $"{where}: a card, not a band across the panel");
                        Assert.That(box.xMin, Is.GreaterThanOrEqualTo(panel.xMin - 0.5f), $"{where}: inside the panel's left edge");
                        Assert.That(box.xMax, Is.LessThanOrEqualTo(panel.xMax + 0.5f), $"{where}: inside the panel's right edge");
                        Assert.That(box.yMax, Is.LessThanOrEqualTo(panel.yMax + 0.5f), $"{where}: inside the panel's end");
                        Assert.That(hint.yMax, Is.LessThanOrEqualTo(panel.yMax + 0.5f), $"{where}: the hint row inside the panel");
                        Assert.That(hint.height, Is.GreaterThan(20f), $"{where}: the hint row is not crushed");
                        Assert.That(view.SpoilsFit, Is.True, $"{where}: no row of the spoils reaches past its column");
                        foreach (var r in rows)
                        {
                            Assert.That(r.worldBound.height, Is.GreaterThanOrEqualTo(20f), $"{where}: a row is laid out");
                            Assert.That(r.worldBound.yMax, Is.LessThanOrEqualTo(box.yMax + 0.5f), $"{where}: a row is not cut off by the band");
                            var count = r.Q<Label>(className: "br-stolen-count")!;
                            Assert.That(count.worldBound.xMax, Is.LessThanOrEqualTo(box.xMax + 0.5f), $"{where}: a count is not cut off");
                        }
                        if (!stealOnly)
                        {
                            var drop = view.ItemRowElement(0);
                            Assert.That(drop != null && Shown(drop), Is.True, $"{where}: the drop is still listed");
                            Assert.That((TextOf(drop!, "br-item-name"), TextOf(drop!, "br-item-count")), Is.EqualTo(("Potion", "×2")), where);
                        }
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
                FFXU.Runtime.Looks.LiveLook.Set(wasClassic, "ResultsStolenTests");
            }
        }

        [TestCase(2725, 1343, false, TestName = "16:9 UI scale 75%, the owner's window")]
        [TestCase(2725, 1343, true, TestName = "16:9 UI scale 75%, the owner's window, Classic")]
        [TestCase(2560, 1080, false, TestName = "21:9 UI scale 100%")]
        [TestCase(1707, 720, true, TestName = "21:9 UI scale 150%, Classic")]
        [TestCase(1600, 1200, true, TestName = "4:3 UI scale 100%, Classic")]
        [TestCase(1024, 768, false, TestName = "4:3 UI scale 162%")]
        public void TenStealsWithALongNameStayWholeInsideThePanelOnUltrawideAndSmallScreens(int width, int height, bool classic)
        {
            // Lane B461 review: more steals than the card has rows (ten: five thieves, two kinds each), one name far too
            // long and one count of 99, at the owner's window, on an ultrawide screen and in the small sizes: every row
            // shown is whole inside the card, the card inside the panel, the rest counted up, the hint row kept
            bool wasClassic = FFXU.Runtime.Looks.LiveLook.Classic;
            try
            {
                FFXU.Runtime.Looks.LiveLook.Set(classic, "ResultsStolenTests");
                using var host = new EditorPanelHost(width, height);
                BattleEndView.SuppressBackdrop = true;
                SpoilsModelStage.SuppressRender = true;
                using var view = new BattleEndView(host.Root, host.Ui);
                try
                {
                    typeof(BattleData).GetMethod("Forget", Any)!.Invoke(BattleData.Shared, null);
                    string longName = string.Concat(System.Linq.Enumerable.Repeat("Supreme Gem of the ", 8));
                    var text = Text();
                    var kernel = (Dictionary<int, string>)typeof(UiText).GetField("_kernel", Any)!.GetValue(text)!;
                    kernel[Tonic] = longName;
                    var end = Results(gilWon: 500, state: 0x1c, (Potion, 2));
                    var s = Snap(end, "Tidus Tidus Tidus", "Yuna", "Auron", "Wakka", "Rikku");
                    view.Staged = end;
                    view.StagedView = StealsView((0, Tonic, 99, 0), (0, Potion, 1, 0), (1, Potion + 11, 2, 0), (1, Potion + 12, 3, 0),
                        (2, Tonic, 4, 0), (2, Potion + 13, 5, 0), (3, Potion + 14, 6, 0), (3, Potion + 15, 7, 0), (4, Tonic, 8, 0),
                        (4, Potion + 16, 9, 0));
                    Settle(host, view, s, text);

                    string where = $"{width}x{height} {(classic ? "Classic" : "Remastered")}";
                    Assert.That(view.Open, Is.True, $"{where}: the results show");
                    Assert.That(view.ClassicLookActive, Is.EqualTo(classic), where);
                    int shown = view.StolenRowsShown;
                    Assert.That(shown, Is.GreaterThanOrEqualTo(1), $"{where}: at least one row");
                    Assert.That(shown, Is.LessThanOrEqualTo(BattleEndView.MaxStolenRows), where);
                    var rows = StolenRows(view);
                    Assert.That(rows.Count, Is.EqualTo(shown), where);
                    var band = view.StolenElement.worldBound;
                    var panel = view.PanelElement.worldBound;
                    var spoils = view.SpoilsElement.worldBound;
                    Assert.That(Inside(band, spoils), $"{where}: the card {band} inside the spoils row {spoils}");
                    Assert.That(Inside(band, panel), $"{where}: the card inside the panel {panel}");
                    Assert.That(view.HintElement.worldBound.yMax, Is.LessThanOrEqualTo(panel.yMax + 0.5f), $"{where}: hint inside");
                    Assert.That(TextOf(view.StolenElement, "br-stolen-more"), Is.EqualTo(shown < 10 ? "+" + (10 - shown) + " more" : ""),
                        $"{where}: the rest are counted up");
                    for (int i = 0; i < rows.Count; i++)
                    {
                        var r = rows[i].worldBound;
                        Assert.That(Inside(r, band), $"{where}: row {i} {r} inside the card {band}");
                        var name = rows[i].Q<Label>(className: "br-stolen-name")!;
                        var count = rows[i].Q<Label>(className: "br-stolen-count")!;
                        Assert.That(name.worldBound.xMax, Is.LessThanOrEqualTo(count.worldBound.xMin + 0.5f), $"{where}: row {i}: name");
                        Assert.That(count.worldBound.xMax, Is.LessThanOrEqualTo(r.xMax + 0.5f), $"{where}: row {i}: the count inside");
                    }
                    TestContext.WriteLine($"{where}: {shown} of 10 steals shown, card {band.height:0.0} px, panel {panel.height:0.0} px");
                }
                finally
                {
                    BattleEndView.SuppressBackdrop = false;
                    SpoilsModelStage.SuppressRender = false;
                }
            }
            finally { FFXU.Runtime.Looks.LiveLook.Set(wasClassic, "ResultsStolenTests"); }
        }
        [Test]
        public void AnAddedUpCountPastTheTimesSeriesReadsItsOwnNumber()
        {
            // the band adds one thief's steals of one item up (each record keeps at most 99): three of them are 297,
            // past the last string of the x series (255)
            using var host = new EditorPanelHost(1600, 900);
            BattleEndView.SuppressBackdrop = true;
            SpoilsModelStage.SuppressRender = true;
            using var view = new BattleEndView(host.Root, host.Ui);
            try
            {
                typeof(BattleData).GetMethod("Forget", Any)!.Invoke(BattleData.Shared, null);
                var end = Results();
                var s = Snap(end, "Tidus", "Yuna");
                var text = Text();
                view.Staged = end;
                view.StagedView = StealsView((0, Tonic, 99, 0), (0, Tonic, 99, 0), (0, Tonic, 99, 0));
                Settle(host, view, s, text);
                Assert.That(StolenRows(view).Count, Is.EqualTo(1), "one row for the one thief and item");
                Assert.That(RowText(StolenRows(view)[0]), Is.EqualTo(("Tidus", "Hi-Potion", "×297")));

                // the edge of the series: 255 is its last string, 256 is the first past it
                view.StagedView = StealsView((0, Tonic, 99, 0), (0, Tonic, 99, 0), (0, Tonic, 57, 0));
                Settle(host, view, s, text);
                Assert.That(RowText(StolenRows(view)[0]), Is.EqualTo(("Tidus", "Hi-Potion", "×255")));
                view.StagedView = StealsView((0, Tonic, 99, 0), (0, Tonic, 99, 0), (0, Tonic, 58, 0));
                Settle(host, view, s, text);
                Assert.That(RowText(StolenRows(view)[0]), Is.EqualTo(("Tidus", "Hi-Potion", "×256")));
            }
            finally
            {
                BattleEndView.SuppressBackdrop = false;
                SpoilsModelStage.SuppressRender = false;
            }
        }

        [Test]
        public void ReadingTheStealsEveryFrameAllocatesNothing()
        {
            // in a battle the view takes the native side's records each frame (BattleData.Refresh), a full list too
            var view = StealsView();
            var bytes = new byte[FfxGame.StolenRecord * BattleView.MaxStolen];
            for (int i = 0; i < BattleView.MaxStolen; i++)
            {
                bytes[FfxGame.StolenRecord * i] = (byte)(i % 7);
                bytes[FfxGame.StolenRecord * i + 1] = 99;
                bytes[FfxGame.StolenRecord * i + 2] = 0x01;
                bytes[FfxGame.StolenRecord * i + 3] = 0x20;
            }
            view.StolenCount = BattleData.ReadStolen(BattleView.MaxStolen, bytes, view);
            long perFrame = Allocations.LeastBytes(() =>
            {
                long before = AllocCounter.TotalBytes();
                for (int f = 0; f < 600; f++) view.StolenCount = BattleData.StolenCount(true, BattleView.MaxStolen, bytes, view);
                return AllocCounter.Since(before);
            });
            Assert.That(perFrame, Is.EqualTo(0L), "32 steal records read per frame must allocate nothing");
            Assert.That(view.StolenCount, Is.EqualTo(BattleView.MaxStolen));
            Assert.That((view.Stolen[31].Actor, view.Stolen[31].Item, view.Stolen[31].Count), Is.EqualTo((3, Tonic, 99)), "the list was really read");
        }

    /// <summary>
    /// Lane B461: whether <paramref name="inner"/> lies wholly inside <paramref name="outer"/> (half a pixel of grace).
    /// Unity's <c>Rect.Contains</c> leaves a rect's far edges out, and the stolen card ends on the spoils row's edge.
    /// </summary>
    private static bool Inside(Rect inner, Rect outer) => inner.xMin >= outer.xMin - 0.5f && inner.xMax <= outer.xMax + 0.5f
        && inner.yMin >= outer.yMin - 0.5f && inner.yMax <= outer.yMax + 0.5f;

    }
}
