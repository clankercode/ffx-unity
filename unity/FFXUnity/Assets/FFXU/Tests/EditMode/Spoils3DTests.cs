#nullable enable
using System;
using System.Collections.Generic;
using FFXU.Api;
using FFXU.Runtime;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.Battle;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests.EditMode
{
    public sealed class Spoils3DTests
    {
        [TestCase(0x4001, "w001", false)]
        [TestCase(0x4007, "w007", false)]
        [TestCase(0x402e, "w046", false)]
        [TestCase(0x4041, "w065", false)]
        [TestCase(0x4042, "w066", true)]
        [TestCase(0x404b, "w075", true)]
        [TestCase(0x4062, "w098", true)]
        public void WeaponAndArmorModelIdsFormatToChrWepNames(int modelId, string expectedName, bool expectedArmor)
        {
            Assert.That(SpoilsModelResolver.ModelName(modelId), Is.EqualTo(expectedName));
            Assert.That(SpoilsModelResolver.IsArmorModel(modelId), Is.EqualTo(expectedArmor));
        }

        [TestCase(0)]
        [TestCase(0x4000)]
        [TestCase(0x0001)]
        [TestCase(0x1001)]
        [TestCase(0x5001)]
        [TestCase(-1)]
        public void NonEquipmentModelIdsReturnNull(int modelId)
        {
            Assert.That(SpoilsModelResolver.ModelName(modelId), Is.Null);
            Assert.That(SpoilsModelResolver.IsArmorModel(modelId), Is.False);
        }

        [Test]
        public void CollectResolvesWeaponsAndArmorSkipsUnusedAndInvalidOwners()
        {
            var spoils = new List<GearSpoil>
            {
                new GearSpoil { Used = true, NameId = 0x5001, Character = 0 },  // Brotherhood -> w001
                new GearSpoil { Used = false, NameId = 0x5001, Character = 1 }, // unused
                new GearSpoil { Used = true, NameId = 0x504a, Character = 0 },  // Endless Road (shield) -> w070
                new GearSpoil { Used = true, NameId = 0x5000, Character = 7 },  // Seymour (>=7) -> skipped
                new GearSpoil { Used = true, NameId = 0x504a, Character = 1 },  // Solomon Ring -> w075
            };
            var table = new Dictionary<long, int>
            {
                [0x5001L | (0L << 16)] = 0x4001,
                [0x504aL | (0L << 16)] = 0x4046,
                [0x504aL | (1L << 16)] = 0x404b,
            };
            var entries = new List<SpoilModelEntry>();
            int count = SpoilsModelResolver.Collect(spoils,
                k => table.TryGetValue(k, out int v) ? v : 0,
                g => $"gear-{g.NameId:x4}-{g.Character}",
                entries);

            Assert.That(count, Is.EqualTo(3));
            Assert.That(entries[0].ModelName, Is.EqualTo("w001"));
            Assert.That(entries[0].IsArmor, Is.False);
            Assert.That(entries[0].SpoilIndex, Is.EqualTo(0));
            Assert.That(entries[1].ModelName, Is.EqualTo("w070"));
            Assert.That(entries[1].IsArmor, Is.True);
            Assert.That(entries[1].SpoilIndex, Is.EqualTo(1));
            Assert.That(entries[2].ModelName, Is.EqualTo("w075"));
            Assert.That(entries[2].IsArmor, Is.True);
            Assert.That(entries[2].SpoilIndex, Is.EqualTo(3));
        }

        [Test]
        public void CollectPendingDeduplicatesAndSkipsNonEquipmentIds()
        {
            var view = new BattleView();
            // w001 (0x4001), w066 (0x4042), duplicate w001, a non-equipment id, then w007
            ushort[] ids = { 0x4001, 0x4042, 0x4001, 0x1001, 0x4007 };
            Array.Copy(ids, view.SpoilModels, ids.Length);
            view.SpoilModelCount = ids.Length;
            var pending = new List<string>();
            Assert.That(SpoilsModelResolver.CollectPending(view, pending), Is.EqualTo(3));
            Assert.That(pending, Is.EqualTo(new[] { "w001", "w066", "w007" }));
            view.Clear();
            Assert.That(view.SpoilModelCount, Is.EqualTo(0));
            Assert.That(SpoilsModelResolver.CollectPending(view, pending), Is.EqualTo(0));
        }

        [Test]
        public void RulesDefaultOnInBothLooksAndRespectCliOverride()
        {
            var prefs = new UserSettings();
            Assert.That(prefs.Spoils3D, Is.True, "3D spoils defaults on in both looks");
            Assert.That(SpoilsModelRules.Enabled(prefs.Spoils3D, classic: false, cliOverride: null), Is.True);
            Assert.That(SpoilsModelRules.Enabled(prefs.Spoils3D, classic: true, cliOverride: null), Is.True,
                "lane B121: 3D spoils defaults on in Classic too");
            Assert.That(SpoilsModelRules.Enabled(prefs.Spoils3D, classic: true, cliOverride: true), Is.True);
            Assert.That(SpoilsModelRules.Enabled(false, classic: true, cliOverride: null), Is.False);
            Assert.That(SpoilsModelRules.Enabled(true, classic: true, cliOverride: false), Is.False);
            Assert.That(SpoilsModelRules.Enabled(prefs.Spoils3D, classic: false, cliOverride: false), Is.False);
            Assert.That(SpoilsModelRules.Enabled(false, classic: false, cliOverride: true), Is.True);

            Assert.That(SpoilsModelRules.Label(prefs, classicOverride: true, arg: _ => null), Is.EqualTo("On"));
            Assert.That(SpoilsModelRules.Label(prefs, classicOverride: true, arg: k => k == "spoils-3d" ? "off" : null),
                Is.EqualTo("Off"));
            Assert.That(SpoilsModelRules.Label(prefs, classicOverride: false, arg: _ => null), Is.EqualTo("On"));
            Assert.That(SpoilsModelRules.Label(prefs, classicOverride: false, arg: k => k == "spoils-3d" ? "off" : null),
                Is.EqualTo("Off"));

            prefs.Spoils3D = false;
            Assert.That(SpoilsModelRules.Label(prefs, classicOverride: true, arg: _ => null), Is.EqualTo("Off"));
            Assert.That(SpoilsModelRules.Label(prefs, classicOverride: true, arg: k => k == "spoils-3d" ? "on" : null),
                Is.EqualTo("On"));
            prefs.Spoils3D = true;

            var overridden = prefs.WithOverrides(k => k == "spoils-3d" ? "off" : null, _ => false);
            Assert.That(overridden.Spoils3D, Is.False);
        }

        [Test]
        public void SettingsRowStaysUnlockedAndToggleableInClassic()
        {
            var prefs = UserSettings.Current;
            bool savedClassic = prefs.ClassicLook;
            bool savedSpoils = prefs.Spoils3D;
            GameObject? host = null;
            PauseView? view = null;
            try
            {
                FFXU.Runtime.Looks.LiveLook.ResetForTest(classic: true, pinned: false);
                prefs.ClassicLook = true;
                prefs.Spoils3D = true;

                host = new GameObject("Spoils3D classic settings test");
                var ui = host.AddComponent<Ui>();
                view = new PauseView(new UnityEngine.UIElements.VisualElement(), ui);
                view.OpenForTest();
                var options = view.Options;
                options.Show(null, null);
                options.SetCategory(OptionsPanel.InterfacePage);

                Assert.That(options.TryRowTextForTest(OptionsPanel.InterfacePage, "3D spoils", out string rowText), Is.True);
                Assert.That(rowText, Does.Contain("On").And.Not.Contain("Classic look"));
                Assert.That(options.TryRowEnabledForTest(OptionsPanel.InterfacePage, "3D spoils", out bool enabled, out bool greyed), Is.True);
                Assert.That(enabled, Is.True, "3D spoils row is unlocked in Classic");
                Assert.That(greyed, Is.False, "3D spoils row is not greyed in Classic");

                Assert.That(options.FocusAndStepRowForTest(OptionsPanel.InterfacePage, "3D spoils", 1), Is.True);
                Assert.That(prefs.Spoils3D, Is.False, "toggling 3D spoils in Classic updates the setting");
                Assert.That(options.TryRowTextForTest(OptionsPanel.InterfacePage, "3D spoils", out string rowAfter), Is.True);
                Assert.That(rowAfter, Does.Contain("Off"));
            }
            finally
            {
                view?.Dispose();
                if (host != null) UnityEngine.Object.DestroyImmediate(host);
                prefs.ClassicLook = savedClassic;
                prefs.Spoils3D = savedSpoils;
                FFXU.Runtime.Looks.LiveLook.ResetForTest(classic: savedClassic, pinned: false);
            }
        }

        [TestCase(1920, 1080, 3, 1, false, Description = "16:9, 3 party, 1 drop")]
        [TestCase(1920, 1080, 3, 3, false, Description = "16:9, 3 party, 3 drops")]
        [TestCase(1920, 1080, 3, 6, false, Description = "16:9, 3 party, 6 drops")]
        [TestCase(1920, 1080, 7, 1, false, Description = "16:9, 7 party tight, 1 drop")]
        [TestCase(1920, 1080, 7, 6, false, Description = "16:9, 7 party tight, 6 drops")]
        [TestCase(2560, 1080, 3, 2, false, Description = "21:9, 3 party, 2 drops")]
        [TestCase(2560, 1080, 7, 6, false, Description = "21:9, 7 party tight, 6 drops")]
        [TestCase(1024, 768, 3, 2, false, Description = "4:3, 3 party, 2 drops")]
        [TestCase(1024, 768, 7, 6, false, Description = "4:3, 7 party tight, 6 drops")]
        [TestCase(1920, 1080, 4, 4, true, Description = "16:9, 4 party, exchange")]
        [TestCase(1024, 768, 7, 6, true, Description = "4:3, 7 party, exchange")]
        public void LayoutNeverOverlapsTextRowsOrColumnBoundsAtAllAspects(
            int screenW, int screenH, int partyCount, int dropCount, bool exchange)
        {
            // Derive exact UI Toolkit panel size under ScaleWithScreenSize (Expand) + SafeArea.Fit.
            Vector2Int reference = SafeArea.Reference(screenW, screenH);
            float scale = Mathf.Min(screenW / (float)reference.x, screenH / (float)reference.y);
            float panelW = screenW / scale;
            float panelH = screenH / scale;
            Rect safe = SafeArea.Fit(panelW, panelH);

            // BattleEndView .br-root (padding 24) + .br-panel (width 90%, max-width 1080, padding 14/22/12/22).
            float availPanelW = Mathf.Min(1080f, (safe.width - 48f) * 0.9f);
            float availPanelH = safe.height - 48f;
            float innerW = availPanelW - 44f;

            bool tight = partyCount > 4;
            float headH = tight ? 30f : 36f;
            float apHeadH = 24f;
            float memberRowsH = exchange
                ? (tight ? Mathf.Ceil(partyCount / 3f) : Mathf.Ceil(partyCount / 2f)) * 32f
                : partyCount * (tight ? 32f : 46f);
            float fullBannerH = exchange ? 38f : 0f;
            float hintH = 44f;
            float spoilsMarginTop = 10f;
            float spoilsH = availPanelH - 26f - headH - apHeadH - memberRowsH - spoilsMarginTop - fullBannerH - hintH;

            // Column width: 3 columns in normal results, 2 columns in gear exchange (margin 6px each side, padding 10px each side).
            int cols = exchange ? 2 : 3;
            float colInnerW = (innerW + 12f) / cols - 12f - 20f;
            float colInnerH = spoilsH - 15f; // padding top 7 + bottom 8

            // Text rows occupying the top of _gearColumn: title (28) + optional exchange top margin (24) + gear rows.
            float rowH = exchange ? (tight ? 32f : 36f) : (tight ? 28f : 36f);
            float textRowsBottom = 28f + (exchange ? 24f : 0f) + dropCount * rowH;
            float remainingH = colInnerH - textRowsBottom;

            var plan = SpoilsModelLayout.Compute(dropCount, colInnerW, remainingH);

            if (remainingH >= SpoilsModelLayout.TopMargin + SpoilsModelLayout.MinTileSize)
            {
                Assert.That(plan.VisibleCount, Is.GreaterThan(0),
                    $"Expected at least 1 visible 3D tile with {remainingH:F1}px remaining");
            }

            // Tray sits strictly below textRowsBottom and within [0, colInnerW] x [textRowsBottom, colInnerH].
            if (!plan.Empty)
            {
                if (plan.Caption > 0f)
                {
                    Assert.That(plan.TileSize, Is.GreaterThanOrEqualTo(SpoilsModelLayout.MinCaptionTileSize),
                        "Tiles under 64 px must omit captions rather than truncate labels");
                }
                Assert.That(textRowsBottom + plan.TotalHeight, Is.LessThanOrEqualTo(colInnerH + 0.5f),
                    "Tray must not exceed the column bottom");
                var rects = new Rect[plan.VisibleCount];
                for (int i = 0; i < plan.VisibleCount; i++)
                {
                    Rect local = plan.TileRect(i);
                    Rect inCol = new Rect(local.x, textRowsBottom + local.y, local.width, local.height);
                    Assert.That(inCol.yMin, Is.GreaterThanOrEqualTo(textRowsBottom + SpoilsModelLayout.TopMargin - 0.1f),
                        $"Tile {i} overlaps text rows");
                    Assert.That(inCol.xMin, Is.GreaterThanOrEqualTo(-0.1f));
                    Assert.That(inCol.xMax, Is.LessThanOrEqualTo(colInnerW + 0.5f), $"Tile {i} overflows column width");
                    Assert.That(inCol.yMax, Is.LessThanOrEqualTo(colInnerH + 0.5f), $"Tile {i} overflows column height");
                    for (int j = 0; j < i; j++)
                        Assert.That(inCol.Overlaps(rects[j]), Is.False, $"Tile {i} overlaps tile {j}");
                    rects[i] = inCol;
                }
            }
        }

        [Test]
        public void EquipmentColumnKeepsItsRowsSoOnlyTheTrayGivesWay()
        {
            // Review (six members, eight rows of equipment at 1861x1024): the panel was full, so flex shrank the
            // equipment list to make room for the tray. The tray was laid out under the list's box, over the rows that
            // still drew below it, and the layout and its check both took that box for the rows' end. Now only the tray
            // gives way: the stylesheet keeps every other child of the column at its height.
            string uss = System.IO.File.ReadAllText("Assets/FFXU/Runtime/UI/Resources/ffxu-battle-results.uss");
            Assert.That(uss, Does.Contain($".{BattleEndView.GearColumnClass} > * {{ flex-shrink: 0; }}"),
                "the gear column's title and list must never shrink");

            // with too little room under the rows the solver shows nothing rather than cover them. Eight models: the
            // smallest tray is one row of three at the minimum size without captions, plus the '+N more' line (78).
            Assert.That(SpoilsModelLayout.Compute(8, 304f, 77f).Empty, Is.True);
            var least = SpoilsModelLayout.Compute(8, 304f, 78f);
            Assert.That(least.Empty, Is.False);
            Assert.That(least.VisibleCount, Is.EqualTo(3));
            Assert.That(least.TileSize, Is.EqualTo(SpoilsModelLayout.MinTileSize));
            Assert.That(least.TotalHeight, Is.LessThanOrEqualTo(78.5f));
        }

        [Test]
        public void BattleViewBytesNeverCarrySpoilModels()
        {
            // Review (B92/B85 merge): header byte 71 and the bytes after the compare block belong to other lanes
            // (B85's reserve count and records, B92's v5 target masks). A packet with byte 71 set and a tail after
            // the compare block must parse as before and give no spoil models: those come from
            // ffxu_battle_spoil_models only.
            const int compareSize = 44, pieceSize = 20;
            var bytes = new byte[72 + compareSize + 4];
            bytes[0] = (byte)'F'; bytes[1] = (byte)'X'; bytes[2] = (byte)'B'; bytes[3] = (byte)'V';
            bytes[4] = 4; bytes[6] = 72; bytes[12] = 1; bytes[40] = 72; bytes[43] = 8;
            bytes[68] = 1; bytes[69] = compareSize; bytes[70] = pieceSize;
            bytes[71] = 2;
            int tail = 72 + compareSize;
            bytes[tail] = 0x07; bytes[tail + 1] = 0x40;
            bytes[tail + 2] = 0x46; bytes[tail + 3] = 0x40;

            var view = new BattleView();
            Assert.That(view.Parse(bytes, bytes.Length), Is.True);
            Assert.That(view.Compare.Open, Is.True);
            Assert.That(view.SpoilModelCount, Is.EqualTo(0));
        }

        [Test]
        public void LayoutCapsLongDropListsAndReportsExtraCount()
        {
            var planTall = SpoilsModelLayout.Compute(8, 310f, 300f);
            Assert.That(planTall.VisibleCount, Is.EqualTo(SpoilsModelLayout.MaxSlots));
            Assert.That(planTall.ExtraCount, Is.EqualTo(2));

            var planTight = SpoilsModelLayout.Compute(8, 310f, 110f);
            Assert.That(planTight.VisibleCount, Is.EqualTo(SpoilsModelLayout.MaxColumns));
            Assert.That(planTight.ExtraCount, Is.EqualTo(5));
        }

        [Test]
        public void SmallTilesOmitCaptionsToAvoidTruncation()
        {
            // B107 review: 6 members + 6 pieces at 16:9 yielded 52 px tiles with truncated captions ("フラタ…").
            // When captions would push tiles below 64 px, the solver drops captions (which also recovers 16 px/row).
            var tightSix = SpoilsModelLayout.Compute(6, 290f, 154f);
            Assert.That(tightSix.Empty, Is.False);
            Assert.That(tightSix.VisibleCount, Is.EqualTo(6));
            Assert.That(tightSix.Caption, Is.EqualTo(0f));
            Assert.That(tightSix.TileSize, Is.GreaterThanOrEqualTo(SpoilsModelLayout.MinTileSize));

            // Narrow width that forces tile size < 64 px even with ample height also omits captions.
            var narrowThree = SpoilsModelLayout.Compute(3, 180f, 200f);
            Assert.That(narrowThree.Empty, Is.False);
            Assert.That(narrowThree.TileSize, Is.LessThan(SpoilsModelLayout.MinCaptionTileSize));
            Assert.That(narrowThree.Caption, Is.EqualTo(0f));

            // Ample width and height (>= 64 px tiles) keeps captions.
            var roomy = SpoilsModelLayout.Compute(3, 300f, 160f);
            Assert.That(roomy.Empty, Is.False);
            Assert.That(roomy.TileSize, Is.GreaterThanOrEqualTo(SpoilsModelLayout.MinCaptionTileSize));
            Assert.That(roomy.Caption, Is.EqualTo(SpoilsModelLayout.CaptionHeight));
        }

        [Test]
        public void LayoutHidesCleanlyWhenTooLittleHeightRemains()
        {
            var plan = SpoilsModelLayout.Compute(3, 300f, 40f);
            Assert.That(plan.Empty, Is.True);
            Assert.That(plan.VisibleCount, Is.EqualTo(0));
            Assert.That(plan.TotalHeight, Is.EqualTo(0f));
        }
    }
}
