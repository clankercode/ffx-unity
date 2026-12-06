#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using FFXU.Api;
using FFXU.Interop;
using FFXU.Runtime;
using FFXU.Runtime.Looks;
using FFXU.Runtime.Looks.Water;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.Battle;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering.Universal;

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
                options.SuppressSaveForTest = true;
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
                prefs.ClassicLook = savedClassic;
                prefs.Spoils3D = savedSpoils;
                view?.Dispose();
                if (host != null) UnityEngine.Object.DestroyImmediate(host);
                FFXU.Runtime.Looks.LiveLook.ForgetForTest();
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

        [Test]
        public void ItemIconUvMatchesSheet0x3dc0LayoutWithHalfTexelInset()
        {
            const int texW = 1024, texH = 512;
            float halfX = 0.5f / texW;
            float halfY = 0.5f / texH;

            // Icon 0 (col 0, row 0): top-left cell of 256x128 logical sheet (v=1 at top in Unity Texture2D).
            var uv0 = ItemIcons.IconUv(0, texW, texH);
            Assert.That(uv0.xMin, Is.EqualTo(halfX).Within(1e-6f));
            Assert.That(uv0.xMax, Is.EqualTo(15f / 256f - halfX).Within(1e-6f));
            Assert.That(uv0.yMax, Is.EqualTo(1f - halfY).Within(1e-6f));
            Assert.That(uv0.yMin, Is.EqualTo(1f - 18f / 128f + halfY).Within(1e-6f));

            // Icon 22 (Potion: col 5, row 1) and icon 34 (Power Sphere: col 0, row 2).
            var uvPotion = ItemIcons.IconUv(22, texW, texH);
            Assert.That(uvPotion.xMin, Is.EqualTo(5f * 15f / 256f + halfX).Within(1e-6f));
            Assert.That(uvPotion.yMax, Is.EqualTo(1f - 18f / 128f - halfY).Within(1e-6f));

            var uvSphere = ItemIcons.IconUv(34, texW, texH);
            Assert.That(uvSphere.xMin, Is.EqualTo(halfX).Within(1e-6f));
            Assert.That(uvSphere.yMax, Is.EqualTo(1f - 36f / 128f - halfY).Within(1e-6f));

            // Adjacent cells do not overlap.
            var uvNext = ItemIcons.IconUv(23, texW, texH);
            Assert.That(uvPotion.Overlaps(uvNext), Is.False);
            Assert.That(uv0.Overlaps(uvSphere), Is.False);

            // Boundary and invalid indices.
            Assert.That(ItemIcons.IconUv(ItemIcons.MaxIconIndex, texW, texH).width, Is.GreaterThan(0f));
            Assert.That(ItemIcons.IconUv(-1, texW, texH), Is.EqualTo(default(Rect)));
            Assert.That(ItemIcons.IconUv(ItemIcons.MaxIconIndex + 1, texW, texH), Is.EqualTo(default(Rect)));
            Assert.That(ItemIcons.IconUv(0, 0, texH), Is.EqualTo(default(Rect)));
        }

        [Test]
        public void ItemIconsCachesLookupsPerSessionAndRejectsNonItems()
        {
            var tex = new Texture2D(1024, 512, TextureFormat.RGBA32, false);
            int calls = 0;
            try
            {
                ItemIcons.SetForTest(tex, id => { calls++; return id == 0x2000 ? 22 : id == 0x2046 ? 34 : -1; });
                Assert.That(ItemIcons.Ready, Is.True);
                Assert.That(ItemIcons.IconOf(0x2000), Is.EqualTo(22));
                Assert.That(ItemIcons.IconOf(0x2000), Is.EqualTo(22));
                Assert.That(calls, Is.EqualTo(1), "second lookup must hit session cache");
                Assert.That(ItemIcons.IconOf(0x2046), Is.EqualTo(34));
                Assert.That(calls, Is.EqualTo(2));
                Assert.That(ItemIcons.IconOf(0x3000), Is.EqualTo(-1), "commands are not items");
                Assert.That(ItemIcons.IconOf(0x2fff), Is.EqualTo(-1), "out-of-range item slot");
                Assert.That(calls, Is.EqualTo(2), "non-items and out-of-range slots must not query native");
            }
            finally
            {
                ItemIcons.ResetForTest();
                UnityEngine.Object.DestroyImmediate(tex);
            }
        }

        [Test]
        public void MenuListShowsItemIconsOnlyOnItemRowsAndHidesWhenCleared()
        {
            var tex = new Texture2D(1024, 512, TextureFormat.RGBA32, false);
            try
            {
                ItemIcons.SetForTest(tex, _ => -1);
                var parent = new UnityEngine.UIElements.VisualElement();
                var list = new MenuList(parent, "test-items", false);
                list.Present(new[] { "Potion", "Attack", "Power Sphere" }, 0, 1, null, null,
                    new[] { "×2", "", "×1" }, null, new[] { 22, -1, 34 });

                Assert.That(list.RowIcon(0), Is.EqualTo(22));
                Assert.That(list.RowIconShown(0), Is.True);
                Assert.That(list.RowIcon(1), Is.EqualTo(-1));
                Assert.That(list.RowIconShown(1), Is.False);
                Assert.That(list.RowIcon(2), Is.EqualTo(34));
                Assert.That(list.RowIconShown(2), Is.True);

                // Re-presenting without icons hides previously shown icon elements cleanly.
                list.Present(new[] { "Attack", "Magic" }, 0, 2);
                Assert.That(list.RowIconShown(0), Is.False);
                Assert.That(list.RowIconShown(1), Is.False);
            }
            finally
            {
                ItemIcons.ResetForTest();
                UnityEngine.Object.DestroyImmediate(tex);
            }
        }

        [Test]
        public void ItemIconsFullSheetWrapMissingAtlasNonItemsReleaseAndZeroAlloc()
        {
            const int texW = 1024, texH = 512;
            var uvs = new Rect[ItemIcons.MaxIconIndex + 1];
            for (int i = 0; i <= ItemIcons.MaxIconIndex; i++)
            {
                var uv = ItemIcons.IconUv(i, texW, texH);
                Assert.That(uv.width, Is.GreaterThan(0f), $"icon {i} width");
                Assert.That(uv.height, Is.GreaterThan(0f), $"icon {i} height");
                Assert.That(uv.xMin, Is.GreaterThan(0f).And.LessThan(1f), $"icon {i} xMin");
                Assert.That(uv.xMax, Is.GreaterThan(uv.xMin).And.LessThan(1f), $"icon {i} xMax");
                Assert.That(uv.yMin, Is.GreaterThan(0f).And.LessThan(1f), $"icon {i} yMin");
                Assert.That(uv.yMax, Is.GreaterThan(uv.yMin).And.LessThan(1f), $"icon {i} yMax");
                uvs[i] = uv;
            }
            // Verify 17-column wrap: icon 16 is end of row 0, icon 17 is col 0 of row 1.
            Assert.That(uvs[16].xMax, Is.GreaterThan(0.99f));
            Assert.That(uvs[17].xMin, Is.EqualTo(uvs[0].xMin).Within(1e-6f));
            Assert.That(uvs[17].yMax, Is.LessThan(uvs[16].yMin));
            // No adjacent horizontal or vertical cells overlap.
            for (int i = 0; i <= ItemIcons.MaxIconIndex; i++)
            {
                if (i % ItemIcons.Columns < ItemIcons.Columns - 1)
                    Assert.That(uvs[i].Overlaps(uvs[i + 1]), Is.False, $"horizontal overlap {i}/{i + 1}");
                if (i + ItemIcons.Columns <= ItemIcons.MaxIconIndex)
                    Assert.That(uvs[i].Overlaps(uvs[i + ItemIcons.Columns]), Is.False, $"vertical overlap {i}/{i + ItemIcons.Columns}");
            }

            var tex = new Texture2D(texW, texH, TextureFormat.RGBA32, false);
            try
            {
                // Before atlas is ready / missing file: ItemIconElement stays hidden and IconOf rejects key items & abilities.
                ItemIcons.SetForTest(null, id => id == 0x2000 ? 22 : -1);
                Assert.That(ItemIcons.Ready, Is.False);
                Assert.That(ItemIcons.IconOf(0xa000), Is.EqualTo(-1), "key items are not 0x2xxx items");
                Assert.That(ItemIcons.IconOf(0x3000), Is.EqualTo(-1), "abilities are not 0x2xxx items");
                var el = new ItemIconElement();
                el.SetIcon(22);
                Assert.That(el.Shown, Is.False, "hidden before atlas is ready");
                Assert.That(el.style.display.value, Is.EqualTo(UnityEngine.UIElements.DisplayStyle.None));

                // Once atlas becomes ready, SetIcon shows it and steady-state calls allocate 0 bytes.
                int verBefore = ItemIcons.AtlasVersion;
                ItemIcons.SetForTest(tex, id => id == 0x2000 ? 22 : -1);
                Assert.That(ItemIcons.AtlasVersion, Is.GreaterThan(verBefore));
                el.SetIcon(22);
                Assert.That(el.Shown, Is.True);
                Assert.That(el.style.display.value, Is.EqualTo(UnityEngine.UIElements.DisplayStyle.Flex));

                // Warm up then measure steady-state SetIcon allocation.
                el.SetIcon(22);
                long allocBefore = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < 64; i++) el.SetIcon(22);
                long allocAfter = GC.GetAllocatedBytesForCurrentThread();
                Assert.That(allocAfter - allocBefore, Is.EqualTo(0L), "steady-state ItemIconElement.SetIcon must allocate 0 bytes");

                // Release clears atlas and bumps AtlasVersion.
                int verReady = ItemIcons.AtlasVersion;
                ItemIcons.Release();
                Assert.That(ItemIcons.Ready, Is.False);
                Assert.That(ItemIcons.Atlas, Is.Null);
                Assert.That(ItemIcons.AtlasVersion, Is.GreaterThan(verReady));
            }
            finally
            {
                ItemIcons.ResetForTest();
                UnityEngine.Object.DestroyImmediate(tex);
            }
        }

        [Test]
        public void OldSavedSettingsWithoutSpoils3DLoadWithDefaultTrue()
        {
            string dir = Path.Combine(Path.GetTempPath(), "ffxu-spoils-settings-" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(dir);
                File.WriteAllText(Path.Combine(dir, "settings.json"), "{\"ClassicLook\":true,\"FrameLimit\":60}");
                var loadedOld = UserSettings.Load(dir);
                Assert.That(loadedOld.ClassicLook, Is.True);
                Assert.That(loadedOld.Spoils3D, Is.True, "old saved settings without Spoils3D default to true");

                File.WriteAllText(Path.Combine(dir, "settings.json"), "{\"ClassicLook\":true,\"Spoils3D\":false}");
                var loadedOff = UserSettings.Load(dir);
                Assert.That(loadedOff.Spoils3D, Is.False, "explicit Spoils3D=false is preserved");
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }

        [Test]
        public void GameSettingsArgAndFlagMatchLegacyParsing()
        {
            string[] args =
            {
                "--ignore-argv0=nope",
                "--flag",
                "--x=first",
                "--x=second",
                "--empty=",
                "--space", "value",
                "--foo-bar=123",
                "--utf8=日本語",
            };
            Assert.That(GameSettings.FindArg(args, "ignore-argv0"), Is.Null, "argv[0] ignored");
            Assert.That(GameSettings.HasFlag(args, "ignore-argv0=nope"), Is.False, "argv[0] ignored");
            Assert.That(GameSettings.FindArg(args, "x"), Is.EqualTo("second"), "repeated arg: last wins");
            Assert.That(GameSettings.FindArg(args, "empty"), Is.EqualTo(""), "empty value");
            Assert.That(GameSettings.FindArg(args, "space"), Is.Null, "--x y is not --x=y");
            Assert.That(GameSettings.HasFlag(args, "space"), Is.True, "--x y sets Flag");
            Assert.That(GameSettings.HasFlag(args, "flag"), Is.True);
            Assert.That(GameSettings.HasFlag(args, "missing"), Is.False);
            Assert.That(GameSettings.FindArg(args, "missing"), Is.Null);
            Assert.That(GameSettings.FindArg(args, "foo"), Is.Null, "prefix collision must not match");
            Assert.That(GameSettings.FindArg(args, "foo-bar"), Is.EqualTo("123"));
            Assert.That(GameSettings.FindArg(args, "utf8"), Is.EqualTo("日本語"));
        }

        [Test]
        public void FfxGameTryParseTimingHandlesValidEmptyTruncatedAndNonAscii()
        {
            const string sample = "{\"age\":0.0125,\"interval\":0.033333,\"prev_update\":41,\"previous_update\":41,\"timestamp_usec\":12345678,\"update\":42}";
            Assert.That(FfxGame.TryParseTiming(Encoding.UTF8.GetBytes(sample),
                out long u, out long pu, out long ts, out double age, out double interval), Is.True);
            Assert.That(u, Is.EqualTo(42));
            Assert.That(pu, Is.EqualTo(41));
            Assert.That(ts, Is.EqualTo(12345678));
            Assert.That(age, Is.EqualTo(0.0125).Within(1e-12));
            Assert.That(interval, Is.EqualTo(0.033333).Within(1e-12));

            // Negative values, scientific notation and JSON whitespace.
            const string spaced = " \n{ \"update\": -1 , \"previous_update\":\t-2 , \"timestamp_usec\": 0 , \"age\": 1.5e-3 , \"interval\": 3.3e-2 }\r\n";
            Assert.That(FfxGame.TryParseTiming(Encoding.UTF8.GetBytes(spaced),
                out u, out pu, out ts, out age, out interval), Is.True);
            Assert.That(u, Is.EqualTo(-1));
            Assert.That(pu, Is.EqualTo(-2));
            Assert.That(ts, Is.EqualTo(0));
            Assert.That(age, Is.EqualTo(0.0015).Within(1e-12));
            Assert.That(interval, Is.EqualTo(0.033).Within(1e-12));

            // Empty, truncated, non-ASCII and trailing-garbage inputs must return false.
            string[] bad =
            {
                "",
                "{}",
                "{\"update\":42,\"previous_update\":41,\"timestamp_usec\":10,\"age\":0.1,\"interval\":0.03",
                "{\"update\":42abc,\"previous_update\":41,\"timestamp_usec\":10,\"age\":0.1,\"interval\":0.03}",
                "{\"update\":42,\"previous_update\":41,\"timestamp_usec\":10,\"age\":0.1,\"interval\":日本語}",
                "日本語",
            };
            foreach (string raw in bad)
            {
                Assert.That(FfxGame.TryParseTiming(Encoding.UTF8.GetBytes(raw),
                    out _, out _, out _, out _, out _), Is.False, $"must reject: {raw}");
            }
        }

        [Test]
        public void FfxGameParseFlashMoviesHandlesEmptyTruncatedBracesAndNonAscii()
        {
            Assert.That(FfxGame.ParseFlashMovies(ReadOnlySpan<byte>.Empty, 5, out int c), Is.EqualTo(5));
            Assert.That(c, Is.EqualTo(0));
            Assert.That(FfxGame.ParseFlashMovies(Encoding.UTF8.GetBytes("[]"), 5, out c), Is.EqualTo(5));
            Assert.That(c, Is.EqualTo(0));

            // Compact serde_json output with chocobo.swf > afterSeq.
            var normal = Encoding.UTF8.GetBytes("[{\"draws\":1,\"name\":\"saveload.swf\",\"seq\":3},{\"draws\":2,\"name\":\"chocobo.swf\",\"seq\":7}]");
            Assert.That(FfxGame.ParseFlashMovies(normal, 4, out c), Is.EqualTo(7));
            Assert.That(c, Is.EqualTo(7));
            // Same list with afterSeq == 7 must not re-fire chocobo.
            Assert.That(FfxGame.ParseFlashMovies(normal, 7, out c), Is.EqualTo(7));
            Assert.That(c, Is.EqualTo(0));

            // Whitespace around ':', non-ASCII name, and brace/escaped quote inside a string.
            var tricky = Encoding.UTF8.GetBytes("[{\"name\": \"日本語}\\\"seq\\\":999\", \"seq\": 8}, {\"name\" : \"chocobo.swf\", \"seq\" : 12}]");
            Assert.That(FfxGame.ParseFlashMovies(tricky, 5, out c), Is.EqualTo(12));
            Assert.That(c, Is.EqualTo(12));

            // Truncated object at tail does not crash or invent a chocobo hit.
            var truncated = Encoding.UTF8.GetBytes("[{\"name\":\"box.swf\",\"seq\":9},{\"name\":\"chocobo.swf\",\"seq\":15");
            Assert.That(FfxGame.ParseFlashMovies(truncated, 5, out c), Is.EqualTo(9));
            Assert.That(c, Is.EqualTo(0));
        }

        [Test]
        public void WaterClarityEqualityMatchesValueTypeAndAllocatesZeroBytes()
        {
            var a = new WaterRules.Clarity(35f, 0.85f, 900f);
            var b = new WaterRules.Clarity(35f, 0.85f, 900f);
            var d = WaterRules.Clarity.Clearer;
            Assert.That(a.Equals(b), Is.True);
            Assert.That(a.GetHashCode(), Is.EqualTo(b.GetHashCode()));
            Assert.That(a.Equals(d), Is.False);
            var nan1 = new WaterRules.Clarity(float.NaN, 0.5f, 100f);
            var nan2 = new WaterRules.Clarity(float.NaN, 0.5f, 100f);
            Assert.That(nan1.Equals(nan2), Is.True, "float.Equals matches ValueType.Equals reflexivity on NaN");

            long before = GC.GetAllocatedBytesForCurrentThread();
            bool eq = false;
            for (int i = 0; i < 64; i++) eq ^= a.Equals(b);
            long after = GC.GetAllocatedBytesForCurrentThread();
            Assert.That(after - before, Is.EqualTo(0L), "IEquatable<Clarity> must not box");
        }

        [Test]
        public void ShadowRuleKeyInvalidatesOnRoomChangeAndShadowViewRecoversSunAndCamera()
        {
            Assert.That(ShadowRule.Key("/map/bsil/bsil00/"), Is.EqualTo("bsil00"));
            Assert.That(ShadowRule.Key("/map/bsil/bsil00/"), Is.EqualTo("bsil00"));
            Assert.That(ShadowRule.Key("/map/luca/luca01/"), Is.EqualTo("luca01"));
            Assert.That(ShadowRule.Key(""), Is.EqualTo(""));

            var savedQuality = ShadowSettings.Quality;
            var savedSun = RenderSettings.sun;
            UnityEngine.Light? createdSun = null;
            GameObject? cam1Go = null, cam2Go = null, otherLightGo = null;
            try
            {
                LiveLook.ResetForTest(classic: false, pinned: false);
                ShadowSettings.Apply(new UserSettings { Shadows = (int)ShadowLevel.High }, null);
                cam1Go = new GameObject("ShadowCam1");
                var cam1 = cam1Go.AddComponent<UnityEngine.Camera>();
                cam2Go = new GameObject("ShadowCam2");
                var cam2 = cam2Go.AddComponent<UnityEngine.Camera>();
                otherLightGo = new GameObject("OtherSun");
                var otherLight = otherLightGo.AddComponent<UnityEngine.Light>();
                otherLight.type = LightType.Point;

                var dir = -ShadowRule.FromAngles(50f, 30f);
                var key = new Vector3(0.9f, 0.9f, 0.9f);
                var amb = new Vector3(0.3f, 0.3f, 0.3f);

                ShadowView.Tick("/map/bsil/bsil00/", dir, key, amb, cam1, 0.016f);
                Assert.That(cam1.GetUniversalAdditionalCameraData().renderShadows, Is.True);
                Assert.That(RenderSettings.sun, Is.Not.Null);
                var shadowSun = RenderSettings.sun;
                if (shadowSun != savedSun && shadowSun != null && shadowSun.gameObject.name == "FFXU shadow light")
                    createdSun = shadowSun;

                // External RenderSettings.sun change must be recovered on the next Tick.
                RenderSettings.sun = otherLight;
                ShadowView.Tick("/map/bsil/bsil00/", dir, key, amb, cam1, 0.016f);
                Assert.That(RenderSettings.sun, Is.EqualTo(shadowSun));

                // Switching cameras updates the new camera's renderShadows without stale cache.
                ShadowView.Tick("/map/luca/luca01/", dir, key, amb, cam2, 0.016f);
                Assert.That(cam2.GetUniversalAdditionalCameraData().renderShadows, Is.True);

                // F7 / Classic / Off disables shadows on the active camera.
                LiveLook.ResetForTest(classic: true, pinned: false);
                ShadowSettings.Apply(new UserSettings { Shadows = (int)ShadowLevel.High }, null);
                ShadowView.Tick("/map/luca/luca01/", dir, key, amb, cam2, 0.016f);
                Assert.That(cam2.GetUniversalAdditionalCameraData().renderShadows, Is.False);
            }
            finally
            {
                LiveLook.ForgetForTest();
                ShadowSettings.Apply(new UserSettings { Shadows = (int)savedQuality }, null);
                RenderSettings.sun = savedSun;
                if (createdSun != null) UnityEngine.Object.DestroyImmediate(createdSun.gameObject);
                if (cam1Go != null) UnityEngine.Object.DestroyImmediate(cam1Go);
                if (cam2Go != null) UnityEngine.Object.DestroyImmediate(cam2Go);
                if (otherLightGo != null) UnityEngine.Object.DestroyImmediate(otherLightGo);
            }
        }

        [Test]
        public void GameStateViewSkippedDedupRecordsSecondSkipAfterClearOrRemove()
        {
            var view = new GameStateView { FrameOverride = 1 };
            Actor MakeSkipped(string? model, ushort slot) => new Actor
            {
                Slot = slot,
                Id = 1,
                Model = model,
                Drawn = false,
                Hidden = 0,
                Alpha = 1f,
                World = new float[] { 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1 },
            };
            Snapshot Snap(uint update, ushort map, params Actor[] actors)
            {
                var s = new Snapshot { Update = update };
                s.World.Map = map;
                foreach (var a in actors) s.Actors.Add(a);
                return s;
            }

            var s1 = Snap(1, 0x46, MakeSkipped("c001", 3));
            view.SetStateForTest(null, s1, 1f, 1);
            view.Actors();
            Assert.That(view.Skipped, Is.EquivalentTo(new[] { "c001#3@46" }));

            // Second update with same actor/map does not duplicate; new map records a second skip.
            view.FrameOverride = 2;
            var s2 = Snap(2, 0x46, MakeSkipped("c001", 3));
            view.SetStateForTest(s1, s2, 1f, 2);
            view.Actors();
            Assert.That(view.Skipped.Count, Is.EqualTo(1));

            view.FrameOverride = 3;
            var s3 = Snap(3, 0x47, MakeSkipped("c001", 3));
            view.SetStateForTest(s2, s3, 1f, 3);
            view.Actors();
            Assert.That(view.Skipped, Is.EquivalentTo(new[] { "c001#3@46", "c001#3@47" }));

            // Clearing or removing from public Skipped must allow a real second skip to be recorded again.
            view.Skipped.Clear();
            view.FrameOverride = 4;
            var s4 = Snap(4, 0x46, MakeSkipped("c001", 3));
            view.SetStateForTest(s3, s4, 1f, 4);
            view.Actors();
            Assert.That(view.Skipped, Is.EquivalentTo(new[] { "c001#3@46" }));

            view.Skipped.Remove("c001#3@46");
            view.FrameOverride = 5;
            var s5 = Snap(5, 0x46, MakeSkipped("c001", 3));
            view.SetStateForTest(s4, s5, 1f, 5);
            view.Actors();
            Assert.That(view.Skipped, Is.EquivalentTo(new[] { "c001#3@46" }));
        }

        [Test]
        public void BattleHudViewOverdrivePulseRunsWhileVisibleAndSkipsWhileCovered()
        {
            var prevHud = BattleHudView.Current;
            var prefs = UserSettings.Current;
            bool savedBattleCameras = prefs.BattleCameras;
            try
            {
                prefs.BattleCameras = false;
                var root = new UnityEngine.UIElements.VisualElement();
                var hud = new BattleHudView(root);
                var text = new UiText();
                var b = new Battler { Exists = true, Index = 0, Hp = 520, MaxHp = 520, Mp = 12, MaxMp = 12 };
                var info = new BattlerInfo { Index = 0, Limit = 100, LimitMax = 100 };
                hud.ShowGaugeForTest("Tidus", b, info);

                Assert.That(hud.Shown, Is.True);
                hud.PulseGauges(true);
                Assert.That(hud.GaugeBrightForTest(0), Is.True, "full Overdrive pulses on when HUD is visible");
                hud.PulseGauges(false);
                Assert.That(hud.GaugeBrightForTest(0), Is.False, "full Overdrive pulses off when HUD is visible");

                // While covered (Esc menu), PulseGauges is skipped so hidden elements are not restyled.
                hud.Cover(true);
                Assert.That(hud.Shown, Is.False);
                hud.PulseGauges(true);
                Assert.That(hud.GaugeBrightForTest(0), Is.False, "covered HUD must skip Overdrive pulse");

                // Uncovering resumes pulsing immediately.
                hud.Cover(false);
                Assert.That(hud.Shown, Is.True);
                hud.PulseGauges(true);
                Assert.That(hud.GaugeBrightForTest(0), Is.True, "uncovered HUD resumes Overdrive pulse");

                // Results screen hides battle gauges (_gaugeActors cleared) so hidden gauges stop pulsing.
                var resultsSnap = new Snapshot { Update = 2 };
                resultsSnap.World.Battle = true;
                resultsSnap.Menus.BattleEnd.Open = true;
                hud.Render(resultsSnap, text);
                hud.PulseGauges(false);
                Assert.That(hud.GaugeBrightForTest(0), Is.True, "results screen skips pulsing hidden battle gauges");
            }
            finally
            {
                prefs.BattleCameras = savedBattleCameras;
                _ = prevHud;
            }
        }
    }
}
