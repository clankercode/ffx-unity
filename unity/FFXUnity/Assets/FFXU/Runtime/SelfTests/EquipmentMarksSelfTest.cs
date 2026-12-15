#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using FFXU.Api;
using FFXU.Interop;
using FFXU.Runtime.Allocation;
using FFXU.Runtime.EquipmentMarks;
using FFXU.Runtime.Field.ClickToMove;
using FFXU.Runtime.Looks;
using FFXU.Runtime.RoomMap;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.Battle;
using FFXU.Runtime.UI.FieldMenu;
using FFXU.Runtime.UI.Shop;
using Unity.Profiling;
using UnityEngine;

namespace FFXU.Runtime.SelfTests
{
    /// <summary>
    /// End-to-end lane B391 self-check:
    /// <c>--selftest-equip-marks --devsave=82 --shop-warp=307 --shop-actor=8241 --shop-choice=1
    /// [--equip-marks-shots=DIR] [--shot-prefix=16x9] [--equip-marks-cost=S]</c>.
    /// <para>
    /// Verifies on developer save #82 (no owner saves):
    /// (1) Equip page keeps one steady height across Weapon list-open, Armour slot-select, and Armour list-open in both
    /// Remastered and Classic looks;
    /// (2) Marking equipment (ForSale <c>$</c>, Favourite <c>★</c>) persists across memory clear + reload from FFXU's
    /// data folder;
    /// (3) Weapon shop Sell list pins Favourites first, protects Favourites behind a confirmation prompt before selling,
    /// and "Sell all marked" sells every eligible non-worn ForSale piece one by one through the game's own sell input
    /// with exact gil and count deltas while keeping worn gear and Favourites;
    /// (4) Battle Weapon list shows marks and pins Favourites first in both looks;
    /// (5) Optional frame/work cost sampling (main thread work minus waits, render thread, GPU, and page/shop cost).
    /// Enforces a 5 s stall guard on every wait.
    /// </para>
    /// </summary>
    [DefaultExecutionOrder(200)]
    internal sealed class EquipmentMarksSelfTest : MonoBehaviour
    {
        private const int TriangleScan = 0x2f;
        private const int TalkScan = 0x2e;
        private const int ConfirmScan = 0x1c;
        private const int CancelScan = 0x2d;
        private const int UpScan = 0xc8;
        private const int DownScan = 0xd0;
        private const int RightScan = 0xcd;
        private const int R1Scan = 0x20;
        private const double StallSeconds = 5.0;

        private string? _shotsDir;
        private string _prefix = "";
        private int _warpMap = 307;
        private int _actorId = 8241;
        private int[] _choices = new int[] { 1 };
        private double _costSeconds;
        private bool _done;
        private int _waitSerial;
        private readonly SelfTestProgress _stall = new("EquipMarks");

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Flag("selftest-equip-marks") || GameSettings.Arg("selftest-equip-marks") != null)
                new GameObject("EquipMarks self-check").AddComponent<EquipmentMarksSelfTest>();
        }

        private void Awake()
        {
            _shotsDir = ResolvePath(GameSettings.Arg("equip-marks-shots"));
            string? p = GameSettings.Arg("shot-prefix");
            _prefix = string.IsNullOrEmpty(p) ? "" : p!.Trim() + "-";
            _warpMap = GameSettings.Int("shop-warp", 307);
            _actorId = GameSettings.Int("shop-actor", 8241);
            _choices = ParseChoiceList(GameSettings.Arg("shop-choice"), 1);
            _costSeconds = Math.Min(30, Math.Max(0, GameSettings.Int("equip-marks-cost", 0)));
        }

        private static string? ResolvePath(string? raw)
        {
            if (string.IsNullOrEmpty(raw)) return null;
            return Path.IsPathRooted(raw) ? raw : Path.Combine(Paths.Data, raw);
        }

        private static int[] ParseChoiceList(string? raw, int fallback)
        {
            if (string.IsNullOrEmpty(raw)) return new int[] { fallback };
            var parts = raw!.Split(',');
            var list = new List<int>(parts.Length);
            for (int i = 0; i < parts.Length; i++)
                if (int.TryParse(parts[i].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) && v >= 0)
                    list.Add(v);
            return list.Count > 0 ? list.ToArray() : new int[] { fallback };
        }

        private IEnumerator Start()
        {
            // 1. Wait for field control (boot deadline 90 s).
            double bootDeadline = Time.realtimeSinceStartupAsDouble + 90.0;
            GameHost? host = null;
            Ui? ui = null;
            while (true)
            {
                host = GameHost.Instance;
                ui = Ui.Instance;
                if (host != null && !host.StartupPackPending && host.Started && host.Game != null && ui != null
                    && host.View.Current is { } s && FieldReady(s)
                    && StateView3D.Instance != null && StateView3D.Instance.MapLevel == s.World.Level
                    && s.Menus.MainMask == 0 && !s.Menus.EscMenu)
                {
                    break;
                }
                if (host != null && host.Error.Length != 0)
                {
                    Finish(false, host.Error);
                    yield break;
                }
                if (Time.realtimeSinceStartupAsDouble > bootDeadline)
                {
                    Finish(false, "timed out waiting for field control");
                    yield break;
                }
                if (_stall.Check(Time.realtimeSinceStartupAsDouble, "boot", 0, SelfTestProgress.BootStallSeconds, "field control"))
                { Finish(false, _stall.Message); yield break; }
                yield return null;
            }
            yield return WaitSeconds(0.45);

            var snap = host!.View.Current!;
            Debug.Log($"ffx selftest equip-marks: field ready map={snap.World.Map} level={snap.World.Level} "
                + $"gil={snap.Save.Gil} screen={Screen.width}x{Screen.height}");

            // Start from a clean per-save marks file for deterministic verification.
            EquipmentMarksStore.Current.ClearAll();

            if (_costSeconds > 0)
            {
                yield return MeasureCost("shut", ui!, _costSeconds, expectEquipOpen: false, expectShopOpen: false);
                if (_done) yield break;
            }

            // 2. Open Triangle -> Equipment page.
            yield return OpenEquipmentPage(host, ui!);
            if (_done) yield break;

            var page = ui!.Field.Equipment;

            // Find member with the richest weapon list (>= 4 weapons so we have worn + 2 ForSale + 1 Favourite).
            int bestPos = page.State.PlayerPos;
            int bestWeapons = page.State.WeaponCount;
            int members = page.State.PlayerCount;
            for (int step = 0; step < members; step++)
            {
                if (page.State.WeaponCount > bestWeapons)
                {
                    bestWeapons = page.State.WeaponCount;
                    bestPos = page.State.PlayerPos;
                }
                if (step + 1 < members)
                {
                    byte prev = page.State.PlayerPos;
                    host.TapUpdates(R1Scan);
                    yield return WaitUntil(() => page.State.PlayerPos != prev && page.State.InputReady, $"R1 from {prev}");
                    if (_done) yield break;
                    yield return WaitUpdates(host, 4);
                }
            }
            if (page.State.PlayerPos != bestPos)
            {
                page.OnMemberClick(bestPos);
                yield return WaitUntil(() => page.State.PlayerPos == bestPos && !page.Driver.Busy && page.State.InputReady,
                    $"switch to member pos {bestPos}");
                if (_done) yield break;
                yield return WaitUpdates(host, 4);
            }

            // 3. Steady-size check on EquipmentPage in Remastered and Classic looks.
            LiveLook.Set(false, "equip-marks selftest");
            yield return WaitSeconds(0.2);
            yield return CheckEquipSteadyHeight(host, page, "remastered", captureShots: true);
            if (_done) yield break;

            LiveLook.Set(true, "equip-marks selftest");
            yield return WaitSeconds(0.2);
            yield return CheckEquipSteadyHeight(host, page, "classic", captureShots: false);
            if (_done) yield break;

            LiveLook.Set(false, "equip-marks selftest");
            yield return WaitSeconds(0.2);

            // 4. Mark items on the Equipment page: 1 worn ForSale, 2 non-worn ForSale, 1 non-worn Favourite (later in list).
            page.OnSlotClick(0);
            yield return WaitUntil(() => page.State.ListOpen && page.State.AltMode == 0 && page.State.InputReady, "open weapon list for marking");
            if (_done) yield break;
            yield return WaitSeconds(0.2);

            var nonWornRows = new List<int>();
            int wornRow = -1;
            for (int i = 0; i < page.State.Entries.Count; i++)
            {
                var e = page.State.Entries[i];
                if (!e.Valid || e.IsUnequip) continue;
                if (e.EquippedByCurrent) wornRow = i;
                else if ((e.EquipFlags & 0x0d) == 0) nonWornRows.Add(i); // skip celestial/key unsellable weapons
            }
            if (nonWornRows.Count < 3 || wornRow < 0)
            {
                Finish(false, $"need >=3 non-worn sellable weapons and 1 worn weapon (found nonWorn={nonWornRows.Count}, worn={wornRow})");
                yield break;
            }

            int saleRowA = nonWornRows[0];
            int saleRowB = nonWornRows[1];
            int favRow = nonWornRows[2]; // visible in the 7-row Equip window AND non-zero in Shop Sell!

            var saleIdA = GearIdentity.FromEquipment(page.State.Entries[saleRowA]);
            var saleIdB = GearIdentity.FromEquipment(page.State.Entries[saleRowB]);
            var favId = GearIdentity.FromEquipment(page.State.Entries[favRow]);
            var wornId = GearIdentity.FromEquipment(page.State.Entries[wornRow]);

            // Cycle via EquipmentPage's own toggle helper (matching mouse click / key Z).
            page.CycleMarkAt(wornRow); // None -> ForSale
            page.CycleMarkAt(saleRowA); // None -> ForSale
            page.CycleMarkAt(saleRowB); // None -> ForSale
            page.CycleMarkAt(favRow); // None -> ForSale
            page.CycleMarkAt(favRow); // ForSale -> Favourite
            yield return WaitSeconds(0.25);

            // Verify reload persistence from FFXU's data folder!
            var store = EquipmentMarksStore.Current;
            string saveKey = store.SaveKey;
            if (string.IsNullOrEmpty(saveKey))
            {
                Finish(false, "EquipmentMarksStore.SaveKey was empty after marking");
                yield break;
            }
            store.ClearMemory();
            if (store.Count != 0)
            {
                Finish(false, "ClearMemory did not clear in-memory marks");
                yield break;
            }
            store.SetSaveIdentity(saveKey, forceReload: true);
            if (store.GetMark(in saleIdA) != EquipmentMark.ForSale
                || store.GetMark(in saleIdB) != EquipmentMark.ForSale
                || store.GetMark(in favId) != EquipmentMark.Favourite
                || store.GetMark(in wornId) != EquipmentMark.ForSale)
            {
                Finish(false, $"marks did not survive reload (key={saveKey}, count={store.Count})");
                yield break;
            }
            Debug.Log($"ffx selftest equip-marks: reload persistence OK (key={saveKey}, count={store.Count})");

            // Capture marked Equipment page in both looks.
            LiveLook.Set(false, "equip-marks selftest");
            yield return WaitSeconds(0.25);
            yield return Capture($"{_prefix}01-equip-marked-remastered.png");

            if (_costSeconds > 0)
            {
                yield return MeasureCost("equip-open", ui, _costSeconds, expectEquipOpen: true, expectShopOpen: false);
                if (_done) yield break;
            }

            LiveLook.Set(true, "equip-marks selftest");
            yield return WaitSeconds(0.25);
            yield return Capture($"{_prefix}02-equip-marked-classic.png");
            LiveLook.Set(false, "equip-marks selftest");
            yield return WaitSeconds(0.2);

            // Close Equipment & Triangle menu.
            yield return CloseMenusToField(host, ui);
            if (_done) yield break;

            // 5. Warp to merchant map (307) & walk to actor (8241), open Weapon Shop -> Sell tab.
            snap = host.View.Current!;
            if (_warpMap >= 0 && snap.World.Map != _warpMap)
            {
                if (!host.Game!.RequestMapJump(_warpMap, 0))
                { Finish(false, $"RequestMapJump({_warpMap}) refused: {host.Game.LastError}"); yield break; }
                double warpAt = Time.realtimeSinceStartupAsDouble;
                while (!WarpWait.IsReady(host, _warpMap, requireControl: true) || host.View.Current is not { } ws || !ws.Save.Valid || ws.World.Fading)
                {
                    if (Time.realtimeSinceStartupAsDouble - warpAt > 16.0)
                    { Finish(false, $"warp to map {_warpMap} timed out"); yield break; }
                    if (_stall.Check(Time.realtimeSinceStartupAsDouble, "warp", 0, 16, $"warp to {_warpMap}"))
                    { Finish(false, _stall.Message); yield break; }
                    yield return null;
                }
                yield return WaitSeconds(0.5);
            }

            yield return WalkToActor(host, host.View.Current!, _actorId);
            if (_done) yield break;

            yield return OpenShop(host, ui);
            if (_done) yield break;

            var shop = ui.Shop;
            if (!shop.State.IsWeaponShop)
            { Finish(false, "expected weapon shop"); yield break; }

            // Check steady size between Buy list and Sell list!
            shop.ClickTabForTest(0);
            yield return WaitUntil(() => shop.State.Page == ShopPage.BuyList && shop.State.InputReady, "enter shop BuyList");
            if (_done) yield break;
            yield return WaitSeconds(0.25);
            float buyH = shop.PanelBounds.height;

            shop.ClickTabForTest(1);
            yield return WaitUntil(() => shop.State.Page == ShopPage.SellList && shop.State.InputReady, "enter shop SellList");
            if (_done) yield break;
            yield return WaitSeconds(0.25);
            float sellH = shop.PanelBounds.height;
            Debug.Log($"ffx selftest equip-marks: shop panel height buy={buyH:F1} sell={sellH:F1} diff={Mathf.Abs(buyH - sellH):F1}");
            if (Mathf.Abs(buyH - sellH) > 1.5f)
            { Finish(false, $"shop panel height jumped between Buy ({buyH:F1}) and Sell ({sellH:F1})"); yield break; }

            // Verify Favourite is pinned to display row 0!
            if (shop.Model.RowMarks.Count == 0 || shop.Model.RowMarks[0] != EquipmentMark.Favourite)
            { Finish(false, $"shop Sell row 0 was not Favourite (count={shop.Model.RowMarks.Count}, first={(shop.Model.RowMarks.Count > 0 ? shop.Model.RowMarks[0].ToString() : "none")})"); yield break; }
            if (shop.Model.SellMarkedCount != 2)
            { Finish(false, $"expected SellMarkedCount=2 (skipping worn & favourite), got {shop.Model.SellMarkedCount}"); yield break; }

            // Capture Shop Sell list in both looks.
            LiveLook.Set(false, "equip-marks selftest");
            yield return WaitSeconds(0.2);
            yield return Capture($"{_prefix}03-shop-sell-remastered.png");

            if (_costSeconds > 0)
            {
                yield return MeasureCost("shop-open", ui, _costSeconds, expectEquipOpen: false, expectShopOpen: true);
                if (_done) yield break;
            }

            LiveLook.Set(true, "equip-marks selftest");
            yield return WaitSeconds(0.2);
            yield return Capture($"{_prefix}04-shop-sell-classic.png");
            LiveLook.Set(false, "equip-marks selftest");
            yield return WaitSeconds(0.2);

            // Favourite sale protection: click row 0 (Favourite) to select, wait until cursor lands on it, then click Sell -> must prompt!
            int favGameIdx = shop.Model.DisplayToGame[0];
            uint gilBeforeFav = shop.State.Gil;
            if (shop.State.ListCursor != favGameIdx)
            {
                shop.ClickRowForTest(0);
                yield return WaitUntil(
                    () => shop.State.ListCursor == favGameIdx && !shop.Driver.Busy && shop.State.InputReady,
                    "select Favourite row in shop",
                    progress: () => shop.State.ListCursor);
                if (_done) yield break;
                yield return WaitSeconds(0.15);
            }
            shop.ClickActionForTest();
            yield return WaitSeconds(0.15);
            if (!shop.OwnModalOpen || !shop.OwnModalPromptForTest.Contains("favourite", StringComparison.OrdinalIgnoreCase))
            { Finish(false, $"favourite protection popup did not open (open={shop.OwnModalOpen}, prompt='{shop.OwnModalPromptForTest}')"); yield break; }
            yield return Capture($"{_prefix}05-shop-fav-guard.png");
            shop.ConfirmOwnModalForTest(false);
            yield return WaitSeconds(0.2);
            if (shop.OwnModalOpen || shop.State.Gil != gilBeforeFav)
            { Finish(false, $"cancelling favourite popup failed (open={shop.OwnModalOpen}, gil={shop.State.Gil} vs {gilBeforeFav})"); yield break; }
            Debug.Log("ffx selftest equip-marks: favourite protection OK");

            // Sell all marked: open popup, verify count + gil, capture, confirm Yes, verify exact gil & count deltas!
            uint gilBeforeBatch = shop.State.Gil;
            int equipUsedBefore = shop.State.EquipUsed;
            int expectedBatchCount = shop.Model.SellMarkedCount;
            long expectedBatchGil = shop.Model.SellMarkedGil;

            shop.ClickSellMarkedForTest();
            yield return WaitSeconds(0.15);
            if (!shop.OwnModalOpen
                || !shop.OwnModalPromptForTest.Contains(expectedBatchCount.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal))
            {
                Finish(false, $"Sell Marked modal did not open properly (open={shop.OwnModalOpen}, prompt='{shop.OwnModalPromptForTest}', summary='{shop.OwnModalSummaryForTest}')");
                yield break;
            }
            yield return Capture($"{_prefix}06-shop-sell-marked-confirm.png");

            shop.ConfirmOwnModalForTest(true);
            yield return WaitUntil(
                () => !shop.Driver.SellingBatch && !shop.Driver.Busy && shop.State.Page == ShopPage.SellList && shop.State.InputReady,
                "sell-all marked batch complete",
                progress: () => shop.State.ListCursor + (int)shop.State.Page * 1000 + shop.Driver.BatchSoldCount * 10000);
            if (_done) yield break;
            yield return WaitSeconds(0.35);

            uint gilAfterBatch = shop.State.Gil;
            int equipUsedAfter = shop.State.EquipUsed;
            long gilGain = (long)gilAfterBatch - gilBeforeBatch;
            int countDrop = equipUsedBefore - equipUsedAfter;
            Debug.Log($"ffx selftest equip-marks: sell-all complete sold={countDrop} (equipUsed {equipUsedBefore}->{equipUsedAfter}, expected {expectedBatchCount}) gil=+{gilGain} (expected +{expectedBatchGil}) remainingMarked={shop.Model.SellMarkedCount}");
            if (countDrop != expectedBatchCount || gilGain != expectedBatchGil || shop.Model.SellMarkedCount != 0)
            {
                Finish(false, $"sell-all mismatch: sold={countDrop} (want {expectedBatchCount}), gilGain={gilGain} (want {expectedBatchGil}), remainingMarked={shop.Model.SellMarkedCount}");
                yield break;
            }
            bool favSurvived = store.GetMark(in favId) == EquipmentMark.Favourite
                && shop.Model.DisplayToGame.Count > 0
                && shop.Model.DisplayToGame[0] < shop.State.Sell.Count
                && store.GetMark(GearIdentity.FromShopEntry(shop.State.Sell[shop.Model.DisplayToGame[0]])) == EquipmentMark.Favourite;
            if (!favSurvived)
            {
                Finish(false, "Favourite weapon did not survive Sell All Marked or is no longer pinned first");
                yield break;
            }
            yield return Capture($"{_prefix}07-shop-after-sell-marked.png");

            // Close shop cleanly.
            yield return CloseShopViaCancel(host, ui);
            if (_done) yield break;

            // 6. Mark 1 non-worn Favourite (not at index 0) and 1 non-worn ForSale on every party member
            //    so whoever acts first in battle shows both glyphs and favourites-first reordering!
            yield return OpenEquipmentPage(host, ui);
            if (_done) yield break;
            int battlePrepMembers = (int)page.State.PlayerCount;
            for (int step = 0; step < battlePrepMembers; step++)
            {
                page.OnSlotClick(0);
                yield return WaitUntil(() => page.State.ListOpen && page.State.AltMode == 0 && page.State.InputReady, $"open weapon list member {step}");
                if (_done) yield break;
                yield return WaitUpdates(host, 4);

                int pickSale = -1, pickFav = -1;
                for (int i = 0; i < page.State.Entries.Count; i++)
                {
                    var e = page.State.Entries[i];
                    if (!e.Valid || e.IsUnequip || e.EquippedByCurrent) continue;
                    var id = GearIdentity.FromEquipment(in e);
                    var cur = store.GetMark(in id);
                    if (cur == EquipmentMark.Favourite && pickFav < 0) pickFav = i;
                    else if (cur == EquipmentMark.None && pickSale < 0) pickSale = i;
                }
                if (pickFav < 0)
                {
                    for (int i = page.State.Entries.Count - 1; i >= 0; i--)
                    {
                        var e = page.State.Entries[i];
                        if (!e.Valid || e.IsUnequip || e.EquippedByCurrent || i == pickSale) continue;
                        pickFav = i;
                        break;
                    }
                }
                if (pickSale >= 0)
                    store.SetMark(GearIdentity.FromEquipment(page.State.Entries[pickSale]), EquipmentMark.ForSale);
                if (pickFav >= 0)
                    store.SetMark(GearIdentity.FromEquipment(page.State.Entries[pickFav]), EquipmentMark.Favourite);

                // Back out of list and advance to next member.
                host.TapUpdates(CancelScan);
                yield return WaitUntil(() => !page.State.ListOpen && page.State.InputReady, "close weapon list");
                if (_done) yield break;
                if (step + 1 < battlePrepMembers)
                {
                    byte prev = page.State.PlayerPos;
                    host.TapUpdates(R1Scan);
                    yield return WaitUntil(() => page.State.PlayerPos != prev && page.State.InputReady, $"R1 battle prep {step}");
                    if (_done) yield break;
                    yield return WaitUpdates(host, 4);
                }
            }
            yield return CloseMenusToField(host, ui);
            if (_done) yield break;

            // 7. Request a standard non-tutorial battle and open the Battle Weapon list.
            if (!host.Game!.RequestBattle(34, 0, 0))
            { Finish(false, $"RequestBattle(34) refused: {host.Game.LastError}"); yield break; }

            yield return WaitUntil(() => host.View.Current is { } bs && bs.World.Battle && ui.Battle.PanelOpen
                && BattleData.Shared.View.List.Open && BattleData.Shared.View.List.Depth == 0,
                "battle command window open", maxSeconds: 20.0);
            if (_done) yield break;
            yield return WaitSeconds(0.4);

            // Press Right to open right page (Weapon / Armor / Escape), then confirm Weapon (row 0) once slide-in settles.
            double rightDeadline = Time.realtimeSinceStartupAsDouble + 8.0;
            double nextBattleTap = 0;
            while (!(ui.Battle.GearListActive && BattleData.Shared.View.List.Depth >= 2))
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (now > rightDeadline)
                {
                    var bl = BattleData.Shared.View.List;
                    Finish(false, $"battle weapon list did not open (depth={bl.Depth}, win=0x{bl.Window:x}, count={bl.Count}, cur={bl.Cursor}, gearActive={ui.Battle.GearListActive})");
                    yield break;
                }
                var blNow = BattleData.Shared.View.List;
                if (now >= nextBattleTap && blNow.Open)
                {
                    if (blNow.Depth == 0)
                    {
                        if (SelfTestInput.TapIfIdle(host, RightScan, 2)) nextBattleTap = now + 0.55;
                    }
                    else if (blNow.Depth == 1)
                    {
                        int scan = blNow.Cursor != 0 ? UpScan : ConfirmScan;
                        if (SelfTestInput.TapIfIdle(host, scan, 2)) nextBattleTap = now + 0.50;
                    }
                }
                yield return null;
            }
            yield return WaitSeconds(0.35);

            if (ui.Battle.GearRowMarks.Count == 0 || ui.Battle.GearRowMarks[0] != EquipmentMark.Favourite)
            {
                Finish(false, $"battle weapon list row 0 was not Favourite (count={ui.Battle.GearRowMarks.Count}, row0={(ui.Battle.GearRowMarks.Count > 0 ? ui.Battle.GearRowMarks[0].ToString() : "none")})");
                yield break;
            }
            bool sawBattleForSale = false;
            for (int i = 0; i < ui.Battle.GearRowMarks.Count; i++)
                if (ui.Battle.GearRowMarks[i] == EquipmentMark.ForSale) { sawBattleForSale = true; break; }
            Debug.Log($"ffx selftest equip-marks: battle weapon list OK rows={ui.Battle.GearRowMarks.Count} row0={ui.Battle.GearRowMarks[0]} hasForSale={sawBattleForSale}");

            LiveLook.Set(false, "equip-marks selftest");
            yield return WaitSeconds(0.25);
            yield return Capture($"{_prefix}08-battle-weapon-remastered.png");

            LiveLook.Set(true, "equip-marks selftest");
            yield return WaitSeconds(0.25);
            yield return Capture($"{_prefix}09-battle-weapon-classic.png");
            LiveLook.Set(false, "equip-marks selftest");

            // Clean up our test marks file so we leave no residue.
            store.ClearAll();

            Finish(true, $"steady-size, reload persistence, favourite guard, sell-all (+{gilGain} Gil, {countDrop} sold), and battle weapon list all passed");
        }

        private IEnumerator CheckEquipSteadyHeight(GameHost host, EquipmentPage page, string lookName, bool captureShots)
        {
            // Slot-select (Weapon focused)
            if (page.State.ListOpen)
            {
                host.TapUpdates(CancelScan);
                yield return WaitUntil(() => !page.State.ListOpen && page.State.InputReady, $"close list ({lookName})");
                if (_done) yield break;
            }
            if (page.State.AltMode != 0)
            {
                host.TapUpdates(UpScan);
                yield return WaitUntil(() => page.State.AltMode == 0 && page.State.InputReady, $"focus weapon slot ({lookName})");
                if (_done) yield break;
            }
            yield return WaitSeconds(0.2);
            float hWeaponSlot = page.PanelBounds.height;

            // Open Weapon list
            page.OnSlotClick(0);
            yield return WaitUntil(() => page.State.ListOpen && page.State.AltMode == 0 && page.State.InputReady, $"open weapon list ({lookName})");
            if (_done) yield break;
            yield return WaitSeconds(0.2);
            float hWeaponList = page.PanelBounds.height;
            if (captureShots) yield return Capture($"{_prefix}00a-equip-weapon-{lookName}.png");

            // Back to slot-select, move to Armour slot
            host.TapUpdates(CancelScan);
            yield return WaitUntil(() => !page.State.ListOpen && page.State.InputReady, $"close weapon list ({lookName})");
            if (_done) yield break;
            host.TapUpdates(DownScan);
            yield return WaitUntil(() => page.State.AltMode == 1 && page.State.InputReady, $"focus armour slot ({lookName})");
            if (_done) yield break;
            yield return WaitSeconds(0.2);
            float hArmourSlot = page.PanelBounds.height;
            if (captureShots) yield return Capture($"{_prefix}00b-equip-armour-{lookName}.png");

            // Open Armour list
            page.OnSlotClick(1);
            yield return WaitUntil(() => page.State.ListOpen && page.State.AltMode == 1 && page.State.InputReady, $"open armour list ({lookName})");
            if (_done) yield break;
            yield return WaitSeconds(0.2);
            float hArmourList = page.PanelBounds.height;

            // Return to slot-select Weapon
            host.TapUpdates(CancelScan);
            yield return WaitUntil(() => !page.State.ListOpen && page.State.InputReady, $"close armour list ({lookName})");
            if (_done) yield break;

            float minH = Mathf.Min(Mathf.Min(hWeaponSlot, hWeaponList), Mathf.Min(hArmourSlot, hArmourList));
            float maxH = Mathf.Max(Mathf.Max(hWeaponSlot, hWeaponList), Mathf.Max(hArmourSlot, hArmourList));
            Debug.Log($"ffx selftest equip-marks: equip steady height ({lookName}) weaponSlot={hWeaponSlot:F1} weaponList={hWeaponList:F1} armourSlot={hArmourSlot:F1} armourList={hArmourList:F1} span={maxH - minH:F1}");
            if (maxH - minH > 1.5f)
                Finish(false, $"EquipmentPage height jumped in {lookName}: min={minH:F1}, max={maxH:F1}");
        }

        private IEnumerator OpenEquipmentPage(GameHost host, Ui ui)
        {
            host.TapUpdates(TriangleScan);
            yield return WaitUntil(
                () => host.View.Current is { } cs && (cs.Menus.MainMask & 2u) != 0 && cs.Menus.MainOptionList.Count > 0,
                "Triangle main menu open");
            if (_done) yield break;
            yield return WaitSeconds(0.35);

            var s = host.View.Current!;
            int equipIdx = -1;
            var opts = s.Menus.MainOptionList;
            for (int i = 0; i < opts.Count; i++)
            {
                var o = opts[i];
                if (!o.Enabled) continue;
                string label = o.Name.Length > 0 ? ui.GameText.Raw(o.Name) : ui.GameText.Kernel(o.Id);
                if (label.IndexOf("Equip", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    equipIdx = i;
                    break;
                }
                if (o.Id == 2 && equipIdx < 0) equipIdx = i;
            }
            if (equipIdx < 0)
            { Finish(false, "Equip option not found in Triangle menu"); yield break; }

            double walkDeadline = Time.realtimeSinceStartupAsDouble + StallSeconds;
            while (host.View.Current is { } ws && ws.Menus.MainCursor != equipIdx)
            {
                if (Time.realtimeSinceStartupAsDouble > walkDeadline)
                { Finish(false, "timed out walking main menu cursor to Equip"); yield break; }
                host.TapUpdates(ws.Menus.MainCursor < equipIdx ? DownScan : UpScan);
                yield return WaitUpdates(host, 6);
            }

            host.TapUpdates(ConfirmScan);
            double openDeadline = Time.realtimeSinceStartupAsDouble + 8.0;
            while (!ui.Field.Equipment.Open && Time.realtimeSinceStartupAsDouble < openDeadline)
            {
                yield return WaitUpdates(host, 10);
                if (!ui.Field.Equipment.Open) host.TapUpdates(ConfirmScan);
            }
            yield return WaitUntil(() => ui.Field.Equipment.Open && ui.Field.Equipment.State.InputReady, "Equipment page open");
            yield return WaitSeconds(0.2);
        }

        private IEnumerator CloseMenusToField(GameHost host, Ui ui)
        {
            double deadline = Time.realtimeSinceStartupAsDouble + 10.0;
            double nextTap = 0;
            while (host.View.Current is { } s && (s.Menus.MainMask != 0 || ui.Field.Equipment.Open))
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (now > deadline)
                { Finish(false, $"menus did not close to field (mask=0x{s.Menus.MainMask:x})"); yield break; }
                if (now >= nextTap && SelfTestInput.TapIfIdle(host, CancelScan, 2))
                    nextTap = now + 0.35;
                yield return null;
            }
            yield return WaitSeconds(0.25);
        }

        private IEnumerator WalkToActor(GameHost host, Snapshot s0, int actorId)
        {
            var ctrl = ClickToMoveController.Instance;
            if (ctrl == null) { Finish(false, "ClickToMoveController not installed"); yield break; }
            ctrl.WarmUpNow();
            double navUntil = Time.realtimeSinceStartupAsDouble + 10.0;
            while (!ctrl.HasNav && Time.realtimeSinceStartupAsDouble < navUntil) yield return null;
            if (!ctrl.HasNav) { Finish(false, $"walk mesh failed to load for {s0.World.Level}"); yield break; }
            ctrl.WarmUpNow();

            int targetSlot = -1;
            Vector3 goal = Vector3.zero;
            bool found = false;
            for (int i = 0; i < s0.Actors.Count; i++)
            {
                if (s0.Actors[i].Id == actorId)
                {
                    targetSlot = s0.Actors[i].Slot;
                    goal = GameStateView.FieldPoint(s0.Actors[i].Position);
                    found = true;
                    break;
                }
            }
            if (!found) { Finish(false, $"actor id {actorId} not found in {s0.World.Level}"); yield break; }

            bool hasTalk = false;
            TalkTargetInfo bestTalk = default;
            for (int i = 0; i < ctrl.TalkTargetCount; i++)
            {
                var t = ctrl.GetTalkTarget(i);
                if (t.ActorSlot == targetSlot) { bestTalk = t; hasTalk = true; break; }
            }
            if (!hasTalk)
            {
                float bestSq = 25f * 25f;
                for (int i = 0; i < ctrl.TalkTargetCount; i++)
                {
                    var t = ctrl.GetTalkTarget(i);
                    Vector3 tp = MapData.World(t.PosX, t.PosY, t.PosZ);
                    float d = new Vector3(tp.x - goal.x, 0, tp.z - goal.z).sqrMagnitude;
                    if (d < bestSq) { bestSq = d; bestTalk = t; hasTalk = true; }
                }
            }

            bool started = hasTalk ? ctrl.StartWalkToTalkTarget(bestTalk) : ctrl.StartWalkToWorldPoint(goal);
            if (!started) { Finish(false, $"ClickToMove could not route to actor {actorId}"); yield break; }

            double walkDeadline = Time.realtimeSinceStartupAsDouble + 25.0;
            while (ctrl.IsWalking)
            {
                var s = host.View.Current;
                if (s != null && s.World.Map != s0.World.Map)
                { Finish(false, $"walk left map {s0.World.Map} into {s.World.Map}"); yield break; }
                if (Time.realtimeSinceStartupAsDouble > walkDeadline)
                { ctrl.StopWalk(WalkCancelReason.Stuck); Finish(false, "walk to merchant timed out"); yield break; }
                yield return null;
            }
            yield return WaitSeconds(0.25);
        }

        private IEnumerator OpenShop(GameHost host, Ui ui)
        {
            double deadline = Time.realtimeSinceStartupAsDouble + 25.0;
            double nextTap = 0;
            double choiceReadyAt = 0;
            bool choiceWasShown = false;
            string lastChoiceSig = "";
            int choiceStep = 0;
            while (!ui.Shop.Open)
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (now > deadline)
                { Finish(false, "timed out opening shop"); yield break; }
                var snap = host.View.Current;
                if (snap == null) { yield return null; continue; }
                var choices = ui.Messages.Choices;
                if (choices != null && choices.Shown && choices.Cursor >= 0 && choices.ShownRows > 0)
                {
                    var sb = new System.Text.StringBuilder();
                    for (int i = 0; i < choices.ShownRows; i++)
                        sb.Append($" [{i}]='{choices.RowText(i)}'");
                    string sig = sb.ToString();
                    if (!choiceWasShown || sig != lastChoiceSig)
                    {
                        if (choiceWasShown) choiceStep++;
                        choiceWasShown = true;
                        lastChoiceSig = sig;
                        choiceReadyAt = now + 0.45;
                    }
                    if (now >= choiceReadyAt && now >= nextTap)
                    {
                        int want = choiceStep < _choices.Length ? _choices[choiceStep] : _choices[_choices.Length - 1];
                        if (want >= choices.ShownRows) want = Math.Max(0, choices.ShownRows - 1);
                        if (choices.Cursor < want)
                        { if (SelfTestInput.TapIfIdle(host, DownScan, 2)) nextTap = now + 0.25; }
                        else if (choices.Cursor > want)
                        { if (SelfTestInput.TapIfIdle(host, UpScan, 2)) nextTap = now + 0.25; }
                        else
                        { if (SelfTestInput.TapIfIdle(host, ConfirmScan, 2)) nextTap = now + 0.55; }
                    }
                }
                else
                {
                    if (choiceWasShown) { choiceWasShown = false; lastChoiceSig = ""; choiceStep++; }
                    if (now >= nextTap && SelfTestInput.TapIfIdle(host, snap.Messages.Count > 0 ? ConfirmScan : TalkScan, 2))
                        nextTap = now + 0.4;
                }
                yield return null;
            }
            yield return WaitUntil(() => ui.Shop.Open && ui.Shop.State.Ready && ui.Shop.State.InputReady, "shop ready");
        }

        private IEnumerator CloseShopViaCancel(GameHost host, Ui ui)
        {
            double start = Time.realtimeSinceStartupAsDouble;
            double nextTap = 0;
            while (ui.Shop.Open || ((host.View.Current?.Menus.MainMask ?? 0) & ShopState.ShopMask) != 0)
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (now - start > StallSeconds)
                { Finish(false, $"shop did not close via Cancel (page={ui.Shop.State.Page})"); yield break; }
                if (now >= nextTap && (!ui.Shop.Open || ui.Shop.State.InputReady) && SelfTestInput.TapIfIdle(host, CancelScan, 2))
                    nextTap = now + 0.35;
                yield return null;
            }
            // Advance any merchant farewell dialogue / choice menu until field control returns.
            double ctrlDeadline = Time.realtimeSinceStartupAsDouble + 12.0;
            nextTap = 0;
            while (host.View.Current is not { } fs || !FieldReady(fs))
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (now > ctrlDeadline)
                { Finish(false, "field control did not return after closing shop"); yield break; }
                var snap = host.View.Current;
                var choices = ui.Messages.Choices;
                if (now >= nextTap)
                {
                    if (choices != null && choices.Shown && choices.ShownRows > 0)
                    {
                        int leave = choices.ShownRows - 1;
                        if (choices.Cursor < leave)
                        {
                            if (SelfTestInput.TapIfIdle(host, DownScan, 2)) nextTap = now + 0.25;
                        }
                        else if (SelfTestInput.TapIfIdle(host, ConfirmScan, 2))
                        {
                            nextTap = now + 0.45;
                        }
                    }
                    else if (snap != null && snap.Messages.Count > 0)
                    {
                        if (SelfTestInput.TapIfIdle(host, ConfirmScan, 2)) nextTap = now + 0.35;
                    }
                }
                yield return null;
            }
            yield return WaitSeconds(0.25);
        }

        private IEnumerator MeasureCost(string label, Ui ui, double seconds, bool expectEquipOpen, bool expectShopOpen)
        {
            int cap = Application.targetFrameRate, vsync = QualitySettings.vSyncCount;
            Application.targetFrameRate = -1;
            QualitySettings.vSyncCount = 0;
            yield return WaitSeconds(0.8);
            var main = ProfilerRecorder.StartNew(ProfilerCategory.Internal, "Main Thread", 4);
            var wait = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Gfx.WaitForPresentOnGfxThread", 4);
            var rt = ProfilerRecorder.StartNew(ProfilerCategory.Render, "CPU Render Thread Frame Time", 4);
            var gp = ProfilerRecorder.StartNew(ProfilerCategory.Render, "GPU Frame Time", 4);
            long uiTicks = 0;
            EquipmentPage.RenderCost = t => uiTicks += t;
            EquipmentPage.PumpCost = t => uiTicks += t;
            ShopView.RenderCost = t => uiTicks += t;
            ShopView.PumpCost = t => uiTicks += t;
            var work = new List<double>(8192);
            var render = new List<double>(8192);
            var gpu = new List<double>(8192);
            var uiMs = new List<double>(8192);
            bool gcKnown = AllocCounter.Available;
            long gcLast = AllocCounter.TotalBytes(), gcBytes = 0;
            int frames = 0, gcFrames = 0;
            bool stateOk = true;
            double end = Time.realtimeSinceStartupAsDouble + seconds;
            yield return null;
            while (Time.realtimeSinceStartupAsDouble < end && !_done)
            {
                yield return null;
                frames++;
                if (main.Valid && main.Count > 0) work.Add(Math.Max(0, main.LastValue - (wait.Valid ? wait.LastValue : 0)) * 1e-6);
                if (rt.Valid && rt.Count > 0 && rt.LastValue > 0) render.Add(rt.LastValue * 1e-6);
                if (gp.Valid && gp.Count > 0 && gp.LastValue > 0) gpu.Add(gp.LastValue * 1e-6);
                if (gcKnown)
                {
                    long gcNow = AllocCounter.TotalBytes();
                    if (gcNow >= gcLast) { gcBytes += gcNow - gcLast; if (gcNow > gcLast) gcFrames++; gcLast = gcNow; }
                    else gcKnown = false;
                }
                uiMs.Add(uiTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency);
                uiTicks = 0;
                stateOk &= ui.Field.Equipment.Open == expectEquipOpen && ui.Shop.Open == expectShopOpen;
            }
            EquipmentPage.RenderCost = null; EquipmentPage.PumpCost = null;
            ShopView.RenderCost = null; ShopView.PumpCost = null;
            main.Dispose(); wait.Dispose(); rt.Dispose(); gp.Dispose();
            Application.targetFrameRate = cap; QualitySettings.vSyncCount = vsync;
            Debug.Log($"ffx selftest equip-marks: cost {label} frames={frames} stateOk={stateOk} "
                + $"main-work {Dist(work)} render {Dist(render)} gpu {Dist(gpu)} ui-view {Dist(uiMs)} "
                + (gcKnown
                    ? $"gc {(frames > 0 ? gcBytes / (double)frames : 0):F0} B/frame ({gcFrames} frames allocating)"
                    : AllocCounter.NotMeasurable));
        }

        private static string Dist(List<double> v)
        {
            if (v.Count == 0) return "n/a";
            v.Sort();
            double sum = 0;
            foreach (var x in v) sum += x;
            double At(double r) => v[Math.Max(0, (int)Math.Ceiling(r * v.Count) - 1)];
            return string.Format(CultureInfo.InvariantCulture, "mean {0:F4} p95 {1:F4} p99 {2:F4} ms (n={3})",
                sum / v.Count, At(.95), At(.99), v.Count);
        }

        private IEnumerator Capture(string name)
        {
            if (string.IsNullOrEmpty(_shotsDir)) yield break;
            string path = Path.Combine(_shotsDir!, name);
            yield return new WaitForEndOfFrame();
            Texture2D? tex = null, rgb = null;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                tex = ScreenCapture.CaptureScreenshotAsTexture();
                rgb = new Texture2D(tex.width, tex.height, TextureFormat.RGB24, false);
                rgb.SetPixels32(tex.GetPixels32());
                rgb.Apply();
                File.WriteAllBytes(path, rgb.EncodeToPNG());
                Debug.Log($"ffx selftest equip-marks: picture {path}");
            }
            finally
            {
                if (tex != null) Destroy(tex);
                if (rgb != null) Destroy(rgb);
            }
        }

        private IEnumerator WaitUntil(Func<bool> predicate, string step, double maxSeconds = StallSeconds, Func<int>? progress = null)
        {
            int serial = ++_waitSerial;
            while (!predicate())
            {
                double now = Time.realtimeSinceStartupAsDouble;
                int p = progress != null ? progress() : serial;
                if (_stall.Check(now, step, p, maxSeconds, step))
                { Finish(false, _stall.Message); yield break; }
                yield return null;
            }
        }

        private static bool FieldReady(Snapshot s) =>
            s.Save.Valid && s.World.PlayerControl && !s.World.MapLoading && !s.World.MapChange && !s.World.Fading;

        private static IEnumerator WaitUpdates(GameHost host, uint delta)
        {
            uint start = host.View.Current?.Update ?? 0;
            double deadline = Time.realtimeSinceStartupAsDouble + StallSeconds;
            while (unchecked((host.View.Current?.Update ?? start) - start) < delta
                && Time.realtimeSinceStartupAsDouble < deadline)
                yield return null;
        }

        private static IEnumerator WaitSeconds(double seconds)
        {
            double until = Time.realtimeSinceStartupAsDouble + seconds;
            while (Time.realtimeSinceStartupAsDouble < until) yield return null;
        }

        private void Finish(bool pass, string why)
        {
            if (_done) return;
            _done = true;
            Debug.Log($"ffx selftest equip-marks: {(pass ? "PASS" : "FAIL")} ({why})");
            SelfTestExit.Quit(pass ? 0 : 1);
        }
    }
}
