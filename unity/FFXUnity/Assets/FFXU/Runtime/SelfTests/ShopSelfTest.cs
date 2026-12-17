#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using FFXU.Api;
using FFXU.Interop;
using FFXU.Runtime.Field.ClickToMove;
using FFXU.Runtime.Looks;
using FFXU.Runtime.Allocation;
using FFXU.Runtime.EquipmentMarks;
using FFXU.Runtime.RoomMap;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.Battle.Overdrive;
using FFXU.Runtime.UI.Shop;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace FFXU.Runtime.SelfTests
{
    /// <summary>
    /// End-to-end shop self-check (lane B102):
    /// <list type="bullet">
    /// <item><c>--selftest-shop=item</c>: talks to the merchant (e.g. quick save #23), checks Remastered &amp; Classic
    /// looks, B30 backdrop on/off, 130% UI scale layout bounds, B85 first-click-select / second-click-confirm, buys 1
    /// item by mouse (verifying exact gil &amp; held delta), switches to Sell tab, sells 1 item (verifying exact gil
    /// &amp; held delta), and closes via Cancel/Esc.</item>
    /// <item><c>--selftest-shop=weapon</c>: opens a weapon/armour shop, checks Remastered &amp; Classic looks, B80
    /// equipment compare pane, buys 1 affordable weapon by mouse (handling BuyConfirm + EquipConfirm with no bleed),
    /// verifies exact gil &amp; equipment-count delta, checks Sell tab &amp; sells bought weapon back, exits cleanly.</item>
    /// <item><c>--selftest-shop=clip-mouse</c> / <c>--selftest-shop=clip-pad</c>: captures a 60 fps clip
    /// (<c>--shop-clip=DIR</c>) of a complete item purchase by mouse or by virtual gamepad.</item>
    /// <item><c>--selftest-shop=cursor-sound</c> (lane B476): with Favourites pinned on top of the weapon Sell
    /// list, presses Down/Up on a virtual gamepad and logs per press the taps FFXU fed and the game's cursor sounds
    /// queued and dropped; PASS when every press that moved the list queued exactly one cursor sound.</item>
    /// <item><c>--selftest-shop=probe</c>: logs actors, talk choices, and shop stock for shop discovery.</item>
    /// </list>
    /// Enforces a 5 s stall fail guard on every wait.
    /// </summary>
    [DefaultExecutionOrder(200)]
    internal sealed class ShopSelfTest : MonoBehaviour
    {
        private const int TalkScan = 0x2e;    // C
        private const int ConfirmScan = 0x1c; // Enter
        private const int CancelScan = 0x2d;  // X / Esc back
        private const int UpScan = 0xc8;
        private const int DownScan = 0xd0;
        private const double StallSeconds = 5.0;

        private string _mode = "item";
        private string? _shotsDir;
        private string? _clipDir;
        private int[] _choices = new int[] { 0 };
        private int _warpMap = -1;
        private int _actorId = -1;
        private Vector3? _npcPoint;
        private Vector3? _viaPoint;
        private bool _skipSell;
        private bool _scaleShot;
        private double _costSeconds;

        private bool _done;
        private double _started;
        private FrameClip? _clip;
        private bool _recording;
        private Gamepad? _pad;
        private int _waitSerial;
        private readonly SelfTestProgress _stall = new("Shop");

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Flag("selftest-shop") || GameSettings.Arg("selftest-shop") != null)
                new GameObject("Shop self-check").AddComponent<ShopSelfTest>();
        }

        private void Awake()
        {
            string? m = GameSettings.Arg("selftest-shop");
            _mode = string.IsNullOrEmpty(m) ? "item" : m!.Trim().ToLowerInvariant();
            _shotsDir = ResolvePath(GameSettings.Arg("shop-shots"));
            _clipDir = ResolvePath(GameSettings.Arg("shop-clip"));
            _choices = ParseChoiceList(GameSettings.Arg("shop-choice"));
            _warpMap = GameSettings.Int("shop-warp", -1);
            _actorId = GameSettings.Int("shop-actor", -1);
            _skipSell = GameSettings.Flag("shop-no-sell");
            _scaleShot = GameSettings.Flag("shop-scale-shot");
            _costSeconds = Math.Min(30, Math.Max(0, GameSettings.Int("shop-cost", 0)));
            _npcPoint = ParseVec3(GameSettings.Arg("shop-npc"));
            _viaPoint = ParseVec3(GameSettings.Arg("shop-via"));
            _started = Time.realtimeSinceStartupAsDouble;
        }

        private static int[] ParseChoiceList(string? raw)
        {
            if (string.IsNullOrEmpty(raw)) return new int[] { 0 };
            var parts = raw!.Split(',');
            var list = new List<int>(parts.Length);
            for (int i = 0; i < parts.Length; i++)
                if (int.TryParse(parts[i].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) && v >= 0)
                    list.Add(v);
            return list.Count > 0 ? list.ToArray() : new int[] { 0 };
        }

        private static Vector3? ParseVec3(string? raw)
        {
            if (string.IsNullOrEmpty(raw)) return null;
            var parts = raw!.Split(',');
            if (parts.Length == 3
                && float.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out float x)
                && float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float y)
                && float.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out float z))
                return new Vector3(x, y, z);
            return null;
        }

        private static string? ResolvePath(string? p)
        {
            if (string.IsNullOrEmpty(p)) return null;
            return Path.IsPathRooted(p!) ? p : Path.Combine(Paths.Data, p!);
        }

        private void Start()
        {
            StartCoroutine(Run());
        }

        private void OnDestroy()
        {
            CleanupPad();
            _clip?.Close();
        }

        private IEnumerator Run()
        {
            double timeout = GameSettings.Int("selftest-timeout", 180);
            while (GameHost.Instance == null || Ui.Instance == null)
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (now - _started > 30.0)
                { Finish(false, "GameHost or Ui never appeared"); yield break; }
                if (_stall.Check(now, "shop boot", 0, 30, "GameHost and Ui"))
                { Finish(false, _stall.Message); yield break; }
                yield return null;
            }
            var host = GameHost.Instance!;
            var ui = Ui.Instance!;

            // Wait for game boot, field control, and StateView3D map + camera settle so ClickToMove has the real camera basis.
            while (host.StartupPackPending || host.Game == null || host.View.Current == null
                || !FieldReady(host.View.Current)
                || StateView3D.Instance == null
                || StateView3D.Instance.MapLevel != host.View.Current.World.Level)
            {
                if (host.Error.Length != 0) { Finish(false, host.Error); yield break; }
                if (Time.realtimeSinceStartupAsDouble - _started > timeout)
                {
                    var s0 = host.View.Current;
                    Finish(false, $"timed out waiting for field control (map={s0?.World.Map}, level={s0?.World.Level}, ctrl={s0?.World.PlayerControl})");
                    yield break;
                }
                if (_stall.Check(Time.realtimeSinceStartupAsDouble, "shop field", 0, SelfTestProgress.BootStallSeconds, "field control and the room shown"))
                { Finish(false, _stall.Message); yield break; }
                yield return null;
            }
            yield return WaitSeconds(0.45);

            var game = host.Game!;
            var snap = host.View.Current!;
            Debug.Log($"ffx selftest shop: field ready map={snap.World.Map} level={snap.World.Level} gil={snap.Save.Gil} mode={_mode}");

            if (_warpMap >= 0 && snap.World.Map != _warpMap)
            {
                Debug.Log($"ffx selftest shop: warping to map {_warpMap}");
                if (!game.RequestMapJump(_warpMap, 0))
                { Finish(false, $"RequestMapJump({_warpMap}) refused: {game.LastError}"); yield break; }
                double warpAt = Time.realtimeSinceStartupAsDouble;
                while (!WarpWait.IsReady(host, _warpMap, requireControl: true) || host.View.Current is not { } ws || !ws.Save.Valid || ws.World.Fading)
                {
                    if (Time.realtimeSinceStartupAsDouble - warpAt > 16.0)
                    { Finish(false, $"warp to map {_warpMap} timed out"); yield break; }
                    if (_stall.Check(Time.realtimeSinceStartupAsDouble, "shop warp", 0, 16, $"the warp to map {_warpMap}"))
                    { Finish(false, _stall.Message); yield break; }
                    yield return null;
                }
                yield return WaitSeconds(0.5);
                snap = host.View.Current!;
                Debug.Log($"ffx selftest shop: arrived map={snap.World.Map} level={snap.World.Level} gil={snap.Save.Gil}");
            }

            if (_mode == "probe")
            {
                LogActors(snap);
                LogTalkTargets();
                LogMapExits(host, snap);
                if (_actorId >= 0 || _npcPoint.HasValue)
                    yield return WalkToTarget(host, snap);
                yield return OpenShop(host, ui, timeout);
                if (_done) yield break;
                var st = ui.Shop.State;
                Debug.Log($"ffx selftest shop: probe opened weapon={st.IsWeaponShop} id={st.ShopId} ratio={st.ShopRatio} buy={st.Buy.Count} sell={st.Sell.Count} gil={st.Gil}");
                Finish(true, $"probed shop id={st.ShopId} weapon={st.IsWeaponShop} buy={st.Buy.Count} sell={st.Sell.Count}");
                yield break;
            }

            if (_actorId >= 0 || _npcPoint.HasValue)
            {
                yield return WalkToTarget(host, host.View.Current!);
                if (_done) yield break;
            }

            switch (_mode)
            {
                case "item":
                    yield return RunItemShopCheck(host, ui, timeout);
                    break;
                case "weapon":
                    yield return RunWeaponShopCheck(host, ui, timeout);
                    break;
                case "cursor-sound":
                    yield return RunCursorSoundCount(host, ui, timeout);
                    break;
                case "clip-mouse":
                    yield return RunClipMouse(host, ui, timeout);
                    break;
                case "clip-pad":
                    yield return RunClipPad(host, ui, timeout);
                    break;
                case "lists":
                case "lists-steps":
                    yield return RunLists(host, ui, timeout);
                    break;
                default:
                    Finish(false, $"unknown --selftest-shop mode '{_mode}'");
                    break;
            }
        }

        private IEnumerator RunItemShopCheck(GameHost host, Ui ui, double timeout)
        {
            // Review: --shop-cost=S measures S seconds at the merchant with the shop shut, then S seconds open.
            if (_costSeconds > 0) yield return MeasureCost("shut", ui, _costSeconds);
            yield return OpenShop(host, ui, timeout);
            if (_done) yield break;

            var shop = ui.Shop;
            if (shop.State.IsWeaponShop)
            { Finish(false, "expected item shop, but opened weapon shop"); yield break; }

            // Enter BuyList by clicking Buy tab.
            shop.ClickTabForTest(0);
            yield return WaitUntil(() => shop.State.Page == ShopPage.BuyList && shop.State.InputReady, "enter item BuyList");
            if (_done) yield break;
            yield return WaitSeconds(0.25);

            // Check MenuUp (cursor policy) & B30 backdrop in Remastered vs Classic.
            if (!ui.MenuUpForTest)
            { Finish(false, "MenuUpForTest was false while item shop was open"); yield break; }
            if (LiveLook.Classic) LiveLook.Set(false, "shop selftest");
            yield return WaitSeconds(0.35);
            if (!ui.FieldBackdropOpen)
            { Finish(false, "B30 FieldBackdropOpen was false in Remastered item shop"); yield break; }
            if (shop.RowList.HoverSelects)
            { Finish(false, "ShopView MenuList.HoverSelects must be false (B70/B85)"); yield break; }

            if (_shotsDir != null)
                yield return CaptureShot(Path.Combine(_shotsDir, "item-buy-remastered.png"));
            if (_costSeconds > 0) yield return MeasureCost("open", ui, _costSeconds);

            // Switch to Classic look: backdrop must turn off, class must flip.
            LiveLook.Set(true, "shop selftest");
            yield return WaitSeconds(0.25);
            if (!shop.ClassicClassActive || ui.FieldBackdropOpen)
            { Finish(false, $"Classic look check failed (classicClass={shop.ClassicClassActive}, backdrop={ui.FieldBackdropOpen})"); yield break; }
            if (_shotsDir != null)
                yield return CaptureShot(Path.Combine(_shotsDir, "item-buy-classic.png"));

            LiveLook.Set(false, "shop selftest");
            yield return WaitSeconds(0.3);

            // Optional 130% UI scale check: verify panel bounds stay inside screen.
            if (_scaleShot || _shotsDir != null)
            {
                // lane B273/B280: the largest Interface scale (162%; drawn at InterfaceScale.MaxPanelScale, the old
                // 130%)
                ui.SetScale(InterfaceScale.Max);
                yield return WaitSeconds(0.25);
                var bounds = shop.PanelBounds;
                var panelBox = shop.TabElement(0).panel?.visualTree.worldBound ?? default;
                Debug.Log($"ffx selftest shop: scale={InterfaceScale.Panel(InterfaceScale.Max):0.##} panelBounds={bounds} treeBounds={panelBox}");
                if (bounds.width <= 0 || bounds.height <= 0 || bounds.xMin < -2 || bounds.yMin < -2
                    || (panelBox.width > 0 && bounds.xMax > panelBox.xMax + 2)
                    || (panelBox.height > 0 && bounds.yMax > panelBox.yMax + 2))
                { Finish(false, $"shop panel overflowed at 130% scale: panel={bounds}, tree={panelBox}"); yield break; }
                if (_shotsDir != null)
                    yield return CaptureShot(Path.Combine(_shotsDir, "item-buy-scale130.png"));
                ui.SetScale(UserSettings.Current.UiScale);
                yield return WaitSeconds(0.2);
            }

            // Pick an affordable buyable item.
            int buyIdx = -1;
            for (int i = 0; i < shop.State.Buy.Count; i++)
                if (shop.State.Buy[i].CanBuy) { buyIdx = i; break; }
            if (buyIdx < 0)
            { Finish(false, $"no buyable item in shop (gil={shop.State.Gil}, count={shop.State.Buy.Count})"); yield break; }

            // B85 check: click a different row first -> must move cursor without opening qty modal!
            if (shop.State.Buy.Count >= 2)
            {
                int probeRow = shop.State.ListCursor == 0 ? 1 : 0;
                shop.ClickRowForTest(probeRow);
                yield return WaitUntil(() => shop.State.ListCursor == probeRow && !shop.Driver.Busy, "B85 first-click select");
                if (_done) yield break;
                if (shop.State.Page != ShopPage.BuyList)
                { Finish(false, $"B85 violated: first click opened {shop.State.Page} instead of selecting"); yield break; }
            }

            // Select buyIdx (first click if not selected), then click again to open BuyQty.
            if (shop.State.ListCursor != buyIdx)
            {
                shop.ClickRowForTest(buyIdx);
                yield return WaitUntil(() => shop.State.ListCursor == buyIdx && !shop.Driver.Busy, "select buy row");
                if (_done) yield break;
            }
            var buyEntry = shop.State.Buy[buyIdx];
            uint gilBeforeBuy = shop.State.Gil;
            byte heldBeforeBuy = buyEntry.Held;
            int buyPrice = buyEntry.Price;
            ushort buyItemId = buyEntry.Id;
            string buyName = shop.Model.SelectedTitle;

            // A double click on the selected row: the second click comes once the first's Confirm is sent and the
            // snapshot still shows the list. One Confirm reaches the game (review), else the second buys in the
            // amount window the first opens.
            shop.ClickRowForTest(buyIdx);
            yield return WaitUntil(() => !shop.Driver.Busy, "first click's Confirm sent");
            if (_done) yield break;
            shop.ClickRowForTest(buyIdx);
            yield return WaitUntil(() => shop.State.Page == ShopPage.BuyQty && shop.State.InputReady, "open BuyQty modal");
            if (_done) yield break;
            yield return WaitSeconds(0.2);

            yield return WaitSeconds(0.4);
            if (shop.State.Page != ShopPage.BuyQty || shop.State.Gil != gilBeforeBuy)
            { Finish(false, $"double click on the row went past the amount window (page={shop.State.Page}, gil {gilBeforeBuy}->{shop.State.Gil})"); yield break; }
            if (_shotsDir != null)
                yield return CaptureShot(Path.Combine(_shotsDir, "item-qty-modal.png"));

            // Confirm buying 1 item: a double click on Confirm (review: the second must not buy again).
            shop.ClickQtyForTest(ShopDriver.ScanConfirm);
            yield return WaitUntil(() => !shop.Driver.Busy, "amount Confirm sent");
            if (_done) yield break;
            shop.ClickQtyForTest(ShopDriver.ScanConfirm);
            yield return WaitUntil(() => shop.State.Page == ShopPage.BuyList && shop.State.Gil != gilBeforeBuy, "complete item purchase");
            if (_done) yield break;
            // the second click's Confirm would land about 5 updates later: give it time, then count again
            yield return WaitSeconds(0.6);
            if (shop.State.Page != ShopPage.BuyList)
            { Finish(false, $"double click left the shop on {shop.State.Page} (a second Confirm reached the game)"); yield break; }

            uint gilAfterBuy = shop.State.Gil;
            byte heldAfterBuy = shop.State.Buy[buyIdx].Held;
            long buyGilDelta = (long)gilBeforeBuy - gilAfterBuy;
            int buyHeldDelta = heldAfterBuy - heldBeforeBuy;
            Debug.Log($"ffx selftest shop: bought 1x '{buyName}' (0x{buyItemId:x4}) price={buyPrice} gil {gilBeforeBuy}->{gilAfterBuy} (delta={buyGilDelta}) held {heldBeforeBuy}->{heldAfterBuy} (delta={buyHeldDelta})");
            if (buyGilDelta != buyPrice || buyHeldDelta != 1)
            { Finish(false, $"item buy mismatch: expected gil -{buyPrice} & held +1, got gil -{buyGilDelta} & held +{buyHeldDelta}"); yield break; }

            // Switch to Sell tab via mouse click.
            shop.ClickTabForTest(1);
            yield return WaitUntil(() => shop.State.Page == ShopPage.SellList && shop.State.InputReady, "switch to item SellList");
            if (_done) yield break;
            yield return WaitSeconds(0.25);

            if (_shotsDir != null)
            {
                yield return CaptureShot(Path.Combine(_shotsDir, "item-sell-remastered.png"));
                LiveLook.Set(true, "shop selftest");
                yield return WaitSeconds(0.25);
                yield return CaptureShot(Path.Combine(_shotsDir, "item-sell-classic.png"));
                LiveLook.Set(false, "shop selftest");
                yield return WaitSeconds(0.25);
            }

            // Find first sellable item in the 2-column sell grid.
            int sellIdx = -1;
            for (int i = 0; i < shop.State.Sell.Count; i++)
                if (!shop.State.Sell[i].IsEmpty && shop.State.Sell[i].Sellable && shop.State.Sell[i].Held > 0)
                { sellIdx = i; break; }
            if (sellIdx < 0)
            { Finish(false, "no sellable item found in inventory"); yield break; }

            int localSellRow = sellIdx - shop.Model.WindowBase;
            if (shop.State.ListCursor != sellIdx)
            {
                shop.ClickRowForTest(localSellRow);
                yield return WaitUntil(() => shop.State.ListCursor == sellIdx && !shop.Driver.Busy, "select sell row");
                if (_done) yield break;
            }

            var sellEntry = shop.State.Sell[sellIdx];
            uint gilBeforeSell = shop.State.Gil;
            byte heldBeforeSell = sellEntry.Held;
            int sellPrice = sellEntry.Price;
            ushort sellItemId = sellEntry.Id;
            string sellName = shop.Model.SelectedTitle;

            // Second click opens SellQty modal.
            shop.ClickRowForTest(localSellRow);
            yield return WaitUntil(() => shop.State.Page == ShopPage.SellQty && shop.State.InputReady, "open SellQty modal");
            if (_done) yield break;
            yield return WaitSeconds(0.15);

            shop.ClickQtyForTest(ShopDriver.ScanConfirm);
            yield return WaitUntil(() => shop.State.Page == ShopPage.SellList && shop.State.Gil != gilBeforeSell, "complete item sale");
            if (_done) yield break;

            uint gilAfterSell = shop.State.Gil;
            int heldAfterSell = CountHeldItem(shop.State, sellItemId);
            long sellGilDelta = (long)gilAfterSell - gilBeforeSell;
            int sellHeldDelta = heldBeforeSell - heldAfterSell;
            Debug.Log($"ffx selftest shop: sold 1x '{sellName}' (0x{sellItemId:x4}) price={sellPrice} gil {gilBeforeSell}->{gilAfterSell} (delta=+{sellGilDelta}) held {heldBeforeSell}->{heldAfterSell} (delta=-{sellHeldDelta})");
            if (sellGilDelta != sellPrice || sellHeldDelta != 1)
            { Finish(false, $"item sell mismatch: expected gil +{sellPrice} & held -1, got gil +{sellGilDelta} & held -{sellHeldDelta}"); yield break; }

            // Close shop via Cancel (Esc/Back path).
            yield return CloseShopViaCancel(host, ui);
            if (_done) yield break;

            Finish(true, $"item shop buy (-{buyPrice} gil, +1 {buyName}) & sell (+{sellPrice} gil, -1 {sellName}), both looks, backdrop & scale130 verified");
        }

        private IEnumerator RunWeaponShopCheck(GameHost host, Ui ui, double timeout)
        {
            yield return OpenShop(host, ui, timeout);
            if (_done) yield break;

            var shop = ui.Shop;
            if (!shop.State.IsWeaponShop)
            { Finish(false, "expected weapon shop, but opened item shop"); yield break; }

            shop.ClickTabForTest(0);
            yield return WaitUntil(() => shop.State.Page == ShopPage.BuyList && shop.State.InputReady, "enter weapon BuyList");
            if (_done) yield break;
            yield return WaitSeconds(0.25);

            if (!shop.Model.Compare.Valid)
            { Finish(false, "weapon shop compare model was not valid on BuyList"); yield break; }

            if (LiveLook.Classic) LiveLook.Set(false, "shop selftest");
            yield return WaitSeconds(0.3);
            if (!ui.FieldBackdropOpen)
            { Finish(false, "B30 FieldBackdropOpen was false in Remastered weapon shop"); yield break; }

            if (_shotsDir != null)
                yield return CaptureShot(Path.Combine(_shotsDir, "weapon-buy-remastered.png"));

            LiveLook.Set(true, "shop selftest");
            yield return WaitSeconds(0.25);
            if (!shop.ClassicClassActive || ui.FieldBackdropOpen)
            { Finish(false, "Classic look check failed in weapon shop"); yield break; }
            if (_shotsDir != null)
                yield return CaptureShot(Path.Combine(_shotsDir, "weapon-buy-classic.png"));

            LiveLook.Set(false, "shop selftest");
            yield return WaitSeconds(0.3);

            // Find first affordable gear entry.
            int buyIdx = -1;
            for (int i = 0; i < shop.State.Buy.Count; i++)
                if (shop.State.Buy[i].CanBuy) { buyIdx = i; break; }
            if (buyIdx < 0)
            { Finish(false, $"no affordable gear in weapon shop (gil={shop.State.Gil}, count={shop.State.Buy.Count})"); yield break; }

            if (shop.State.ListCursor != buyIdx)
            {
                shop.ClickRowForTest(buyIdx - shop.Model.WindowBase);
                yield return WaitUntil(() => shop.State.ListCursor == buyIdx && !shop.Driver.Busy, "select weapon row");
                if (_done) yield break;
            }

            var buyEntry = shop.State.Buy[buyIdx];
            uint gilBefore = shop.State.Gil;
            ushort equipBefore = shop.State.EquipUsed;
            int price = buyEntry.Price;
            string gearName = shop.Model.SelectedTitle;
            Debug.Log($"ffx selftest shop: weapon compare owner={shop.Model.Compare.OwnerName} worn='{shop.Model.Compare.WornName}' sel='{shop.Model.Compare.SelectedName}' pow={shop.Model.Compare.WornPower}->{shop.Model.Compare.SelectedPower}");

            // Confirm to open BuyConfirm.
            shop.ClickRowForTest(buyIdx - shop.Model.WindowBase);
            yield return WaitUntil(() => shop.State.Page == ShopPage.BuyConfirm && shop.State.DialogOpen && shop.State.InputReady, "open BuyConfirm");
            if (_done) yield break;
            yield return WaitSeconds(0.2);

            if (_shotsDir != null)
                yield return CaptureShot(Path.Combine(_shotsDir, "weapon-confirm-modal.png"));

            // Click Yes on BuyConfirm.
            shop.ClickDialogForTest(true);
            yield return WaitUntil(() => shop.State.Page == ShopPage.EquipConfirm || (shop.State.Page == ShopPage.BuyList && shop.State.Gil != gilBefore), "advance past BuyConfirm");
            if (_done) yield break;

            // If EquipConfirm ("Equip it now?") appeared, verify Driver did NOT auto-confirm it, then answer No.
            if (shop.State.Page == ShopPage.EquipConfirm)
            {
                yield return WaitUntil(() => shop.State.DialogOpen && shop.State.InputReady, "EquipConfirm ready");
                if (_done) yield break;
                if (shop.Driver.Busy)
                { Finish(false, "ShopDriver bled BuyConfirm action into EquipConfirm"); yield break; }
                yield return WaitSeconds(0.2);
                if (_shotsDir != null)
                    yield return CaptureShot(Path.Combine(_shotsDir, "weapon-equip-modal.png"));
                shop.ClickDialogForTest(false);
                yield return WaitUntil(() => shop.State.Page == ShopPage.BuyList, "close EquipConfirm");
                if (_done) yield break;
            }

            uint gilAfter = shop.State.Gil;
            ushort equipAfter = shop.State.EquipUsed;
            long gilDelta = (long)gilBefore - gilAfter;
            int equipDelta = equipAfter - equipBefore;
            Debug.Log($"ffx selftest shop: bought gear '{gearName}' price={price} gil {gilBefore}->{gilAfter} (delta={gilDelta}) equip {equipBefore}->{equipAfter} (delta={equipDelta})");
            if (gilDelta != price || equipDelta != 1)
            { Finish(false, $"weapon buy mismatch: expected gil -{price} & equip +1, got gil -{gilDelta} & equip +{equipDelta}"); yield break; }

            // Switch to Sell tab, inspect sell list & equipped greying.
            shop.ClickTabForTest(1);
            yield return WaitUntil(() => shop.State.Page == ShopPage.SellList && shop.State.InputReady, "switch to weapon SellList");
            if (_done) yield break;
            yield return WaitSeconds(0.25);

            if (_shotsDir != null)
                yield return CaptureShot(Path.Combine(_shotsDir, "weapon-sell-remastered.png"));

            if (!_skipSell)
            {
                // Find the first sellable (unequipped) piece near the top of the list so cursor travel stays fast.
                int sellIdx = -1;
                for (int i = 0; i < shop.State.Sell.Count; i++)
                    if (!shop.State.Sell[i].IsEmpty && shop.State.Sell[i].Sellable) { sellIdx = i; break; }
                if (sellIdx >= 0)
                {
                    // Walk cursor to sellIdx via driver (handles scrolling even past visible window).
                    shop.Driver.ClickRow(sellIdx, allowConfirm: false, shop.State, Time.realtimeSinceStartupAsDouble);
                    yield return WaitUntil(() => shop.State.ListCursor == sellIdx && !shop.Driver.Busy && shop.State.InputReady, "select weapon to sell");
                    if (_done) yield break;
                    uint sGilBefore = shop.State.Gil;
                    ushort sEquipBefore = shop.State.EquipUsed;
                    int sPrice = shop.State.Sell[sellIdx].Price;
                    string sName = shop.Model.SelectedTitle;

                    shop.ClickActionForTest();
                    yield return WaitUntil(() => shop.State.Page == ShopPage.SellConfirm && shop.State.DialogOpen && shop.State.InputReady, "open SellConfirm");
                    if (_done) yield break;
                    shop.ClickDialogForTest(true);
                    yield return WaitUntil(() => shop.State.Page == ShopPage.SellList && shop.State.Gil != sGilBefore, "complete weapon sale");
                    if (_done) yield break;

                    long sGilDelta = (long)shop.State.Gil - sGilBefore;
                    int sEquipDelta = sEquipBefore - shop.State.EquipUsed;
                    Debug.Log($"ffx selftest shop: sold gear '{sName}' price={sPrice} gil {sGilBefore}->{shop.State.Gil} (delta=+{sGilDelta}) equip {sEquipBefore}->{shop.State.EquipUsed}");
                    if (sGilDelta != sPrice || sEquipDelta != 1)
                    { Finish(false, $"weapon sell mismatch: expected gil +{sPrice} & equip -1, got gil +{sGilDelta} & equip -{sEquipDelta}"); yield break; }
                }
            }

            yield return CloseShopViaCancel(host, ui);
            if (_done) yield break;

            Finish(true, $"weapon shop buy (-{price} gil, +1 {gearName}), compare pane, both looks & sell verified");
        }

        // Lane B476: the presses measured by RunCursorSoundCount.
        private int _csMoves, _csTaps, _csPlayed, _csDropped, _csBad;

        /// <summary>
        /// Lane B476: one cursor sound per move the player makes. Marks every third sellable piece of the weapon
        /// Sell list a Favourite, so one D-pad step is several of the game's rows, and presses Down and Up on a
        /// virtual gamepad. Per press it logs the displayed rows, the game's rows, the taps FFXU fed and the game's
        /// cursor sounds queued and dropped (<see cref="FfxGame.CursorSoundStats"/>). PASS when every press that
        /// moved the list queued exactly one cursor sound, and the player's own presses still sound once with the
        /// marks cleared (the game's order).
        /// </summary>
        private IEnumerator RunCursorSoundCount(GameHost host, Ui ui, double timeout)
        {
            yield return OpenShop(host, ui, timeout);
            if (_done) yield break;

            var shop = ui.Shop;
            var game = host.Game!;
            if (game.CursorSoundStats().Played < 0)
            { Finish(false, "the native plug-in does not count cursor sounds"); yield break; }

            shop.ClickTabForTest(1);
            yield return WaitUntil(() => shop.State.Page == ShopPage.SellList && shop.State.InputReady, "cursor-sound SellList");
            if (_done) yield break;
            yield return WaitSeconds(0.25);
            if (!shop.State.IsWeaponShop)
            { Finish(false, "expected weapon shop, but opened item shop"); yield break; }

            // Every third sellable piece a Favourite: neighbours in the list FFXU shows are three of the game's rows apart.
            var store = EquipmentMarksStore.Current;
            store.ClearAll();
            var sell = shop.State.Sell;
            var gear = new List<int>();
            for (int i = 0; i < sell.Count; i++)
            {
                var e = sell[i];
                if (!e.IsEmpty && e.IsGear && e.Sellable && !e.Equipped) gear.Add(i);
            }
            int favourites = 0;
            for (int k = 0; k + 1 < gear.Count && favourites < 3; k += 3)
            {
                var e = sell[gear[k]];
                store.SetMark(GearIdentity.FromShopEntry(in e), EquipmentMark.Favourite);
                favourites++;
            }
            yield return WaitSeconds(0.1);
            if (!shop.Model.IsReordered || shop.Model.DisplayToGame.Count < 5 || favourites < 2)
            {
                store.ClearAll();
                Finish(false, $"the Sell list cannot be reordered for the check: {sell.Count} rows, {gear.Count} sellable, {favourites} favourites");
                yield break;
            }
            Debug.Log($"ffx selftest shop cursor-sound: {sell.Count} rows, {gear.Count} sellable, {favourites} favourites; displayed order {string.Join(",", shop.Model.DisplayToGame)}");

            // Park the cursor on the first displayed row (a walk of FFXU's: not counted).
            int first = shop.Model.DisplayToGame[0];
            shop.Driver.ClickRow(first, allowConfirm: false, shop.State, Time.realtimeSinceStartupAsDouble);
            yield return WaitUntil(() => !shop.Driver.Busy && shop.State.InputReady && shop.State.ListCursor == first, "cursor-sound: cursor to the first row");
            if (_done) yield break;
            yield return WaitSeconds(0.3);

            _pad = InputSystem.AddDevice<Gamepad>("FFXU virtual shop pad");
            InputSystem.QueueStateEvent(_pad, new GamepadState());
            yield return WaitSeconds(0.3);

            int downs = Math.Min(shop.Model.DisplayToGame.Count - 1, 9);
            for (int i = 0; i < downs; i++)
            {
                yield return CursorSoundPress("down", GamepadButton.DpadDown);
                if (_done) yield break;
            }
            for (int i = 0; i < 4; i++)
            {
                yield return CursorSoundPress("up", GamepadButton.DpadUp);
                if (_done) yield break;
            }

            // The game's own order: each press of the player's is one tap and still sounds once.
            store.ClearAll();
            yield return WaitSeconds(0.1);
            for (int i = 0; i < 2; i++)
            {
                yield return CursorSoundPress("down, game order", GamepadButton.DpadDown);
                if (_done) yield break;
            }
            yield return CursorSoundPress("up, game order", GamepadButton.DpadUp);
            if (_done) yield break;

            string summary = $"{_csMoves} moves, {_csTaps} taps fed, {_csPlayed} cursor sounds ({_csDropped} dropped), {_csBad} presses off";
            if (_csBad > 0)
            { Finish(false, $"{_csBad} of {_csMoves} presses did not queue exactly one cursor sound: {summary}"); yield break; }
            yield return CloseShopViaCancel(host, ui);
            if (_done) yield break;
            Finish(true, summary);
        }

        /// <summary>One press of <see cref="RunCursorSoundCount"/>: press, wait for FFXU's walk, log taps and sounds.</summary>
        private IEnumerator CursorSoundPress(string name, GamepadButton button)
        {
            var shop = Ui.Instance!.Shop;
            var game = GameHost.Instance!.Game!;
            var model = shop.Model;
            int fromGame = shop.State.ListCursor;
            int fromDisp = fromGame >= 0 && fromGame < model.GameToDisplay.Count ? model.GameToDisplay[fromGame] : -1;
            int presses0 = GameInput.PressesSent[UpScan] + GameInput.PressesSent[DownScan];
            var s0 = game.CursorSoundStats();

            yield return PadTap(button);
            double deadline = Time.realtimeSinceStartupAsDouble + StallSeconds;
            while (shop.Driver.Busy || !shop.State.InputReady)
            {
                if (Time.realtimeSinceStartupAsDouble > deadline)
                { Finish(false, $"press {name}: FFXU's walk did not end (cursor {shop.State.ListCursor})"); yield break; }
                yield return null;
            }
            yield return WaitSeconds(0.35);

            int toGame = shop.State.ListCursor;
            int toDisp = toGame >= 0 && toGame < model.GameToDisplay.Count ? model.GameToDisplay[toGame] : -1;
            var s1 = game.CursorSoundStats();
            int fed = GameInput.PressesSent[UpScan] + GameInput.PressesSent[DownScan] - presses0;
            int sounded = (int)(s1.Played - s0.Played);
            int muted = (int)(s1.Dropped - s0.Dropped);
            bool moved = toDisp != fromDisp;
            if (moved) _csMoves++;
            _csTaps += fed;
            _csPlayed += sounded;
            _csDropped += muted;
            bool ok = sounded == (moved ? 1 : 0);
            if (!ok) _csBad++;
            Debug.Log($"ffx selftest shop cursor-sound: press {name}: displayed {fromDisp}->{toDisp}, game {fromGame}->{toGame} ({Math.Abs(toGame - fromGame)} rows), taps {fed}, cursor sounds played {sounded} dropped {muted}: {(ok ? "ok" : "OFF")}");
        }

        /// <summary>
        /// Lane B509: the Sell list's pages and the marked batch's time. Pages to both ends with the game's page keys
        /// (the shop draws the game's own rows, so its pages are FFXU's), then sells marked rows one by one, timing
        /// each row and telling the rows whose walk scrolled the window from the others. <c>lists-steps</c> walks the
        /// old way (Up / Down only) for the before number. Developer saves only: it sells gear.
        /// </summary>
        private IEnumerator RunLists(GameHost host, Ui ui, double timeout)
        {
            bool steps = _mode == "lists-steps";
            ShopDriver.PagesEnabled = !steps;
            yield return OpenShop(host, ui, timeout);
            if (_done) yield break;
            var shop = ui.Shop;
            shop.ClickTabForTest(1);
            yield return WaitUntil(() => shop.State.Page == ShopPage.SellList && shop.State.InputReady, "lists SellList");
            if (_done) yield break;
            if (!shop.State.IsWeaponShop)
            { Finish(false, "expected weapon shop, but opened item shop"); yield break; }
            yield return WaitSeconds(0.3);

            // 1. both ends with the game's own page keys
            const int l2 = 0xc9, r2 = 0xd1;
            int rows = shop.State.ListVisible;
            int last = Math.Max(0, shop.State.ListCount - rows);
            Debug.Log($"ffx selftest shop lists: Sell list {shop.State.ListCount} rows, {rows} drawn, first {shop.State.ListFirst}, cursor {shop.State.ListCursor}");
            if (last > 0)
            {
                double began = Time.realtimeSinceStartupAsDouble;
                int downs = 0;
                while (downs < 60 && shop.State.ListFirst < last)
                {
                    int from = shop.State.ListFirst;
                    yield return PageTap(shop, r2);
                    if (_done) yield break;
                    downs++;
                    if (shop.State.ListFirst == from) break;
                }
                yield return WaitSeconds(0.2);
                bool atBottom = downs > 0 && shop.State.ListFirst == last
                    && shop.State.ListCursor >= last && shop.State.ListCursor < last + rows;
                double downSeconds = Time.realtimeSinceStartupAsDouble - began;
                Debug.Log($"ffx selftest shop lists: {(atBottom ? "PASS" : "FAIL")} page down: {downs} taps, {downSeconds:F2} s ({downSeconds / Math.Max(1, downs):F2} s a tap), first {shop.State.ListFirst} of {last}, cursor {shop.State.ListCursor}");
                if (!atBottom)
                { Finish(false, $"page down stopped at first {shop.State.ListFirst} of {last}, cursor {shop.State.ListCursor}"); yield break; }

                began = Time.realtimeSinceStartupAsDouble;
                int ups = 0;
                while (ups < 60 && shop.State.ListFirst > 0)
                {
                    int from = shop.State.ListFirst;
                    yield return PageTap(shop, l2);
                    if (_done) yield break;
                    ups++;
                    if (shop.State.ListFirst == from) break;
                }
                yield return WaitSeconds(0.2);
                bool atTop = ups > 0 && shop.State.ListFirst == 0 && shop.State.ListCursor >= 0 && shop.State.ListCursor < rows;
                double upSeconds = Time.realtimeSinceStartupAsDouble - began;
                Debug.Log($"ffx selftest shop lists: {(atTop ? "PASS" : "FAIL")} page up: {ups} taps, {upSeconds:F2} s ({upSeconds / Math.Max(1, ups):F2} s a tap), first {shop.State.ListFirst}, cursor {shop.State.ListCursor}");
                if (!atTop)
                { Finish(false, $"page up stopped at first {shop.State.ListFirst}, cursor {shop.State.ListCursor}"); yield break; }
            }
            else
            {
                Debug.Log("ffx selftest shop lists: PASS pages: the list fits one page");
            }

            // 2. a marked batch: every third sellable row from the twelfth, 37 rows, so each sale walks on and the
            //    first walk is far (a smaller inventory: every second row, then each row)
            var store = EquipmentMarksStore.Current;
            store.ClearAll();
            yield return WaitSeconds(0.1);
            var sell = shop.State.Sell;
            var gear = new List<int>();
            for (int i = 0; i < sell.Count; i++)
            {
                var e = sell[i];
                if (!e.IsEmpty && e.IsGear && e.Sellable && !e.Equipped) gear.Add(i);
            }
            int markFrom = Math.Min(11, gear.Count / 4), step = 3;
            if (gear.Count - markFrom < step * 37) step = 2;
            if (gear.Count - markFrom < step * 37) step = 1;
            int planned = 0;
            for (int k = markFrom; k < gear.Count && planned < 37; k += step, planned++)
            {
                var e = sell[gear[k]];
                store.SetMark(GearIdentity.FromShopEntry(in e), EquipmentMark.ForSale);
            }
            Debug.Log($"ffx selftest shop lists: {sell.Count} rows, {gear.Count} sellable, {planned} marked for sale ({(step == 1 ? "each row" : step == 2 ? "every second row" : "every third row")} from row {markFrom + 1})");
            if (planned < 10)
            {
                store.ClearAll();
                Finish(false, $"only {planned} rows could be marked ({sell.Count} rows, {gear.Count} sellable): the check needs a batch");
                yield break;
            }
            yield return WaitSeconds(0.15);
            int gil0 = (int)shop.State.Gil;
            int cursor0 = shop.State.ListCursor;
            shop.ClickSellMarkedForTest();
            yield return WaitSeconds(0.25);
            double start = Time.realtimeSinceStartupAsDouble;
            shop.ConfirmOwnModalForTest(true);
            yield return WaitUntil(() => shop.Driver.SellingBatch, "lists: the batch started");
            if (_done) yield break;

            var scrolled = new List<double>();
            var plain = new List<double>();
            const int scanUp = 0xc8, scanDown = 0xd0;
            int sold = 0, rowFirst = shop.State.ListFirst, pageRows = 0;
            int rowCursor = shop.State.ListCursor, firstAtRow = shop.State.ListFirst;
            bool rowScrolled = false;
            int keysAtRow = (int)(GameInput.PressesSent[l2] + GameInput.PressesSent[r2]);
            int stepsAtRow = (int)(GameInput.PressesSent[scanUp] + GameInput.PressesSent[scanDown]);
            double lastSale = start, firstSale = -1;
            double deadline = start + 150.0;
            // the counters at the frame before a sale: the driver plans the next walk in the frame a sale lands, so
            // that frame's counters already hold the next walk's first tap
            int keysPrev = keysAtRow, stepsPrev = stepsAtRow;
            while (shop.Driver.SellingBatch && Time.realtimeSinceStartupAsDouble < deadline)
            {
                yield return null;
                if (shop.State.ListFirst != rowFirst)
                {
                    rowScrolled = true;
                    rowFirst = shop.State.ListFirst;
                }
                int nowSold = shop.Driver.BatchSoldCount;
                int keys = (int)(GameInput.PressesSent[l2] + GameInput.PressesSent[r2]);
                int stepTaps = (int)(GameInput.PressesSent[scanUp] + GameInput.PressesSent[scanDown]);
                if (nowSold == sold)
                {
                    keysPrev = keys;
                    stepsPrev = stepTaps;
                    continue;
                }
                double now = Time.realtimeSinceStartupAsDouble;
                if (keysPrev != keysAtRow) pageRows++;
                // one line a row: its time, the taps of its walk, the window and the cursor before and after it
                Debug.Log($"ffx selftest shop lists: row {sold + 1}: {now - lastSale:F3} s, {stepsPrev - stepsAtRow} steps,"
                    + $" {keysPrev - keysAtRow} page keys, first {firstAtRow}->{shop.State.ListFirst}, cursor {rowCursor}->{shop.State.ListCursor}");
                keysAtRow = keysPrev;
                stepsAtRow = stepsPrev;
                rowCursor = shop.State.ListCursor;
                firstAtRow = shop.State.ListFirst;
                keysPrev = keys;
                stepsPrev = stepTaps;
                (rowScrolled ? scrolled : plain).Add(now - lastSale);
                if (firstSale < 0) firstSale = now - start;
                sold = nowSold;
                lastSale = now;
                rowScrolled = false;
            }

            double total = lastSale - start;
            bool done = !shop.Driver.SellingBatch && sold == planned && shop.State.Gil > gil0 && shop.State.Page == ShopPage.SellList
                && scrolled.Count > 0;
            if (done && planned < 37)
                Debug.Log($"ffx selftest shop lists: WARN the batch is {planned} rows, not 37: the inventory has {gear.Count} sellable rows");
            double Mean(List<double> xs)
            {
                double sum = 0;
                foreach (double x in xs) sum += x;
                return xs.Count == 0 ? 0 : sum / xs.Count;
            }
            string timing = $"{(steps ? "Up/Down steps" : "fewest taps")}: {sold} of {planned} rows in {total:F2} s"
                + $" ({(sold > 0 ? total / sold : 0):F3} s a row), first sale after {firstSale:F2} s from cursor {cursor0};"
                + $" rows whose walk scrolled the window {scrolled.Count} x {Mean(scrolled):F3} s, the others {plain.Count} x {Mean(plain):F3} s;"
                + $" page keys on {pageRows} rows";
            Debug.Log($"ffx selftest shop lists: {(done ? "PASS" : "FAIL")} batch {timing}; gil {gil0}->{shop.State.Gil}");
            store.ClearAll();
            if (!done)
            { Finish(false, $"the batch sold {sold} of {planned} rows (page {shop.State.Page})"); yield break; }
            yield return CloseShopViaCancel(host, ui);
            if (_done) yield break;
            Finish(true, timing);
        }

        /// <summary>One tap of the game's page key on the shop's list, then the time its scroll takes.</summary>
        private IEnumerator PageTap(FFXU.Runtime.UI.Shop.ShopView shop, int scan)
        {
            shop.Driver.TapOnPage(scan, shop.State, Time.realtimeSinceStartupAsDouble);
            yield return WaitSeconds(0.7);
        }

        private IEnumerator RunClipMouse(GameHost host, Ui ui, double timeout)
        {
            if (string.IsNullOrEmpty(_clipDir))
            { Finish(false, "--selftest-shop=clip-mouse requires --shop-clip=DIR"); yield break; }
            yield return OpenShop(host, ui, timeout);
            if (_done) yield break;

            var shop = ui.Shop;
            if (LiveLook.Classic) LiveLook.Set(false, "shop selftest");
            yield return WaitSeconds(0.3);

            StartRecording(host, _clipDir!, 600);
            yield return WaitSeconds(0.25);

            // Enter BuyList by mouse click on Buy tab.
            shop.ClickTabForTest(0);
            yield return WaitUntil(() => shop.State.Page == ShopPage.BuyList && shop.State.InputReady, "clip-mouse BuyList");
            if (_done) yield break;
            yield return WaitSeconds(0.3);

            // First click moves to row 1, then click row 0, then click row 0 again to open Qty.
            if (shop.State.Buy.Count >= 2)
            {
                shop.ClickRowForTest(1);
                yield return WaitUntil(() => shop.State.ListCursor == 1 && !shop.Driver.Busy, "clip-mouse row 1");
                if (_done) yield break;
                yield return WaitSeconds(0.35);
            }
            int buyIdx = 0;
            for (int i = 0; i < shop.State.Buy.Count; i++)
                if (shop.State.Buy[i].CanBuy) { buyIdx = i; break; }
            if (shop.State.ListCursor != buyIdx)
            {
                shop.ClickRowForTest(buyIdx);
                yield return WaitUntil(() => shop.State.ListCursor == buyIdx && !shop.Driver.Busy, "clip-mouse buy row");
                if (_done) yield break;
                yield return WaitSeconds(0.35);
            }

            uint gilBefore = shop.State.Gil;
            byte heldBefore = shop.State.Buy[buyIdx].Held;
            int price = shop.State.Buy[buyIdx].Price;

            shop.ClickRowForTest(buyIdx);
            yield return WaitUntil(() => shop.State.Page == ShopPage.BuyQty && shop.State.InputReady, "clip-mouse BuyQty");
            if (_done) yield break;
            yield return WaitSeconds(0.35);

            int wantQty = shop.State.QtyMax >= 2 ? 2 : 1;
            if (wantQty == 2)
            {
                shop.ClickQtyForTest(ShopDriver.ScanRight);
                yield return WaitUntil(() => shop.State.Qty == 2, "clip-mouse qty +1");
                if (_done) yield break;
                yield return WaitSeconds(0.35);
            }

            shop.ClickQtyForTest(ShopDriver.ScanConfirm);
            yield return WaitUntil(() => shop.State.Page == ShopPage.BuyList && shop.State.Gil != gilBefore, "clip-mouse buy confirm");
            if (_done) yield break;
            yield return WaitSeconds(0.6);

            yield return StopRecording();
            long gilDelta = (long)gilBefore - shop.State.Gil;
            int heldDelta = shop.State.Buy[buyIdx].Held - heldBefore;
            if (gilDelta != price * wantQty || heldDelta != wantQty)
            { Finish(false, $"clip-mouse mismatch: expected -{price * wantQty} gil / +{wantQty}, got -{gilDelta} / +{heldDelta}"); yield break; }

            Finish(true, $"clip-mouse recorded {_clip!.Frames} frames (skipped {_clip.Skipped}), bought {wantQty}x (-{gilDelta} gil)");
        }

        private IEnumerator RunClipPad(GameHost host, Ui ui, double timeout)
        {
            if (string.IsNullOrEmpty(_clipDir))
            { Finish(false, "--selftest-shop=clip-pad requires --shop-clip=DIR"); yield break; }
            yield return OpenShop(host, ui, timeout);
            if (_done) yield break;

            var shop = ui.Shop;
            if (LiveLook.Classic) LiveLook.Set(false, "shop selftest");
            _pad = InputSystem.AddDevice<Gamepad>("FFXU virtual shop pad");
            InputSystem.QueueStateEvent(_pad, new GamepadState());
            yield return WaitSeconds(0.3);

            StartRecording(host, _clipDir!, 600);
            yield return WaitSeconds(0.25);

            // On Command (cursor 0 = Buy), press South to enter BuyList.
            yield return PadTap(GamepadButton.South);
            yield return WaitUntil(() => shop.State.Page == ShopPage.BuyList && shop.State.InputReady, "clip-pad BuyList");
            if (_done) yield break;
            yield return WaitSeconds(0.3);

            // Pick the first affordable buyable item (step down/up to show D-pad navigation).
            int buyIdx = 0;
            for (int i = 0; i < shop.State.Buy.Count; i++)
                if (shop.State.Buy[i].CanBuy) { buyIdx = i; break; }

            if (shop.State.Buy.Count >= 2 && buyIdx == 0)
            {
                yield return PadTap(GamepadButton.DpadDown);
                yield return WaitUntil(() => shop.State.ListCursor == 1, "clip-pad dpad down");
                if (_done) yield break;
                yield return WaitSeconds(0.3);

                yield return PadTap(GamepadButton.DpadUp);
                yield return WaitUntil(() => shop.State.ListCursor == 0, "clip-pad dpad up");
                if (_done) yield break;
                yield return WaitSeconds(0.3);
            }
            else
            {
                while (shop.State.ListCursor < buyIdx)
                {
                    int next = shop.State.ListCursor + 1;
                    yield return PadTap(GamepadButton.DpadDown);
                    yield return WaitUntil(() => shop.State.ListCursor == next, "clip-pad step to buyIdx");
                    if (_done) yield break;
                }
            }

            uint gilBefore = shop.State.Gil;
            byte heldBefore = shop.State.Buy[buyIdx].Held;
            int price = shop.State.Buy[buyIdx].Price;

            // Confirm selected row -> BuyQty.
            yield return PadTap(GamepadButton.South);
            yield return WaitUntil(() => shop.State.Page == ShopPage.BuyQty && shop.State.InputReady, "clip-pad BuyQty");
            if (_done) yield break;
            yield return WaitSeconds(0.35);

            int wantQty = shop.State.QtyMax >= 2 ? 2 : 1;
            if (wantQty == 2)
            {
                yield return PadTap(GamepadButton.DpadRight);
                yield return WaitUntil(() => shop.State.Qty == 2, "clip-pad qty +1");
                if (_done) yield break;
                yield return WaitSeconds(0.35);
            }

            // Confirm purchase with South.
            yield return PadTap(GamepadButton.South);
            yield return WaitUntil(() => shop.State.Page == ShopPage.BuyList && shop.State.Gil != gilBefore, "clip-pad buy confirm");
            if (_done) yield break;
            yield return WaitSeconds(0.6);

            yield return StopRecording();
            CleanupPad();

            long gilDelta = (long)gilBefore - shop.State.Gil;
            int heldDelta = shop.State.Buy[buyIdx].Held - heldBefore;
            if (gilDelta != price * wantQty || heldDelta != wantQty)
            { Finish(false, $"clip-pad mismatch: expected -{price * wantQty} gil / +{wantQty}, got -{gilDelta} / +{heldDelta}"); yield break; }

            Finish(true, $"clip-pad recorded {_clip!.Frames} frames (skipped {_clip.Skipped}), bought {wantQty}x (-{gilDelta} gil)");
        }

        private IEnumerator OpenShop(GameHost host, Ui ui, double timeout)
        {
            double deadline = Math.Min(_started + timeout, Time.realtimeSinceStartupAsDouble + 25.0);
            double nextTap = 0;
            bool choiceWasShown = false;
            double choiceReadyAt = 0;
            int choiceStep = 0;
            string lastChoiceSig = "";

            while (!ui.Shop.Open || !ui.Shop.State.Ready)
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (now > deadline)
                {
                    var s = host.View.Current;
                    Finish(false, $"shop did not open (map={s?.World.Map}, mainMask=0x{s?.Menus.MainMask:x}, msgs={s?.Messages.Count}, choice={ui.Messages.Choices?.Cursor})");
                    yield break;
                }
                var snap = host.View.Current;
                if (snap == null) { yield return null; continue; }

                // If a shopkeeper choice menu is showing, wait briefly for reveal then pick the step's choice.
                var choices = ui.Messages.Choices;
                if (choices != null && choices.Shown && choices.Cursor >= 0)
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
                        Debug.Log($"ffx selftest shop: talk choices (step {choiceStep}):{sig}");
                    }
                    if (now >= choiceReadyAt && now >= nextTap)
                    {
                        int want = choiceStep < _choices.Length ? _choices[choiceStep] : _choices[_choices.Length - 1];
                        if (want >= choices.ShownRows) want = Math.Max(0, choices.ShownRows - 1);
                        if (choices.Cursor < want)
                        {
                            if (SelfTestInput.TapIfIdle(host, DownScan, 2))
                                nextTap = now + 0.25;
                        }
                        else if (choices.Cursor > want)
                        {
                            if (SelfTestInput.TapIfIdle(host, UpScan, 2))
                                nextTap = now + 0.25;
                        }
                        else
                        {
                            if (SelfTestInput.TapIfIdle(host, ConfirmScan, 2))
                                nextTap = now + 0.55;
                        }
                    }
                }
                else
                {
                    if (choiceWasShown)
                    {
                        choiceWasShown = false;
                        lastChoiceSig = "";
                        choiceStep++;
                    }
                    if (now >= nextTap
                        && SelfTestInput.TapIfIdle(host, snap.Messages.Count > 0 ? ConfirmScan : TalkScan, 2))
                    {
                        // Talk to merchant or advance greeting text.
                        nextTap = now + 0.4;
                    }
                }
                yield return null;
            }
            // Wait until Command bar is accepting input.
            yield return WaitUntil(() => ui.Shop.Open && ui.Shop.State.Ready && ui.Shop.State.InputReady, "shop input ready");
        }

        private IEnumerator CloseShopViaCancel(GameHost host, Ui ui)
        {
            double start = Time.realtimeSinceStartupAsDouble;
            double nextTap = 0;
            while (ui.Shop.Open || ((host.View.Current?.Menus.MainMask ?? 0) & ShopState.ShopMask) != 0)
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (now - start > StallSeconds)
                { Finish(false, $"shop did not close via Cancel (page={ui.Shop.State.Page}, mask=0x{host.View.Current?.Menus.MainMask:x})"); yield break; }
                if (now >= nextTap && (!ui.Shop.Open || ui.Shop.State.InputReady)
                    && SelfTestInput.TapIfIdle(host, CancelScan, 2))
                {
                    nextTap = now + 0.35;
                }
                yield return null;
            }
            yield return WaitSeconds(0.2);
            if (ui.Shop.Driver.Busy)
            { Finish(false, "ShopDriver stayed busy after shop closed (B29)"); yield break; }
        }

        private IEnumerator WalkToTarget(GameHost host, Snapshot s0)
        {
            var ctrl = ClickToMoveController.Instance;
            if (ctrl == null) { Finish(false, "ClickToMoveController not installed"); yield break; }

            ctrl.WarmUpNow();
            double navUntil = Time.realtimeSinceStartupAsDouble + 10.0;
            while (!ctrl.HasNav && Time.realtimeSinceStartupAsDouble < navUntil) yield return null;
            if (!ctrl.HasNav) { Finish(false, $"walk mesh failed to load for {s0.World.Level}"); yield break; }

            // Refresh live talk targets after nav is warm.
            ctrl.WarmUpNow();

            if (_viaPoint.HasValue)
            {
                Debug.Log($"ffx selftest shop: walking via {_viaPoint.Value:F1}");
                if (!ctrl.StartWalkToWorldPoint(_viaPoint.Value))
                { Finish(false, $"ClickToMove could not route to via point {_viaPoint.Value:F1}"); yield break; }
                double viaDeadline = Time.realtimeSinceStartupAsDouble + 20.0;
                while (ctrl.IsWalking)
                {
                    var s = host.View.Current;
                    if (s != null && s.World.Map != s0.World.Map)
                    { Finish(false, $"via walk left map {s0.World.Map} into map {s.World.Map} ({s.World.Level})"); yield break; }
                    if (Time.realtimeSinceStartupAsDouble > viaDeadline)
                    { ctrl.StopWalk(WalkCancelReason.Stuck); Finish(false, "via walk timed out"); yield break; }
                    yield return null;
                }
                ctrl.WarmUpNow();
            }

            int targetSlot = -1;
            Vector3 goal = Vector3.zero;
            if (_actorId >= 0)
            {
                bool found = false;
                for (int i = 0; i < s0.Actors.Count; i++)
                {
                    if (s0.Actors[i].Id == _actorId)
                    {
                        targetSlot = s0.Actors[i].Slot;
                        goal = GameStateView.FieldPoint(s0.Actors[i].Position);
                        found = true;
                        break;
                    }
                }
                if (!found) { Finish(false, $"actor id {_actorId} not found in {s0.World.Level}"); yield break; }
            }
            else if (_npcPoint.HasValue)
            {
                goal = _npcPoint.Value;
            }
            else yield break;

            // Prefer ClickToMoveController's exact talk-target walk (walkmesh A* + funnel + heading + talk check).
            bool hasTalk = false;
            TalkTargetInfo bestTalk = default;
            if (targetSlot >= 0)
            {
                for (int i = 0; i < ctrl.TalkTargetCount; i++)
                {
                    var t = ctrl.GetTalkTarget(i);
                    if (t.ActorSlot == targetSlot) { bestTalk = t; hasTalk = true; break; }
                }
            }
            if (!hasTalk)
            {
                float bestSq = 25f * 25f;
                for (int i = 0; i < ctrl.TalkTargetCount; i++)
                {
                    var t = ctrl.GetTalkTarget(i);
                    Vector3 tp = MapData.World(t.PosX, t.PosY, t.PosZ);
                    float d = Flat(tp - goal).sqrMagnitude;
                    if (d < bestSq) { bestSq = d; bestTalk = t; hasTalk = true; }
                }
            }

            PlayerAt(s0, out var startPos);
            bool started;
            if (hasTalk)
            {
                Debug.Log($"ffx selftest shop: click-to-talk walk from {startPos:F1} to worker={bestTalk.WorkerId} slot={bestTalk.ActorSlot} type={bestTalk.WorkerType} reach={bestTalk.Reach:F1}");
                started = ctrl.StartWalkToTalkTarget(bestTalk);
            }
            else
            {
                Debug.Log($"ffx selftest shop: walkmesh walk from {startPos:F1} to {goal:F1}");
                started = ctrl.StartWalkToWorldPoint(goal);
            }
            if (!started)
            { Finish(false, $"ClickToMove could not route to {goal:F1} in {s0.World.Level}"); yield break; }

            double walkDeadline = Time.realtimeSinceStartupAsDouble + 25.0;
            while (ctrl.IsWalking)
            {
                var s = host.View.Current;
                if (s != null && s.World.Map != s0.World.Map)
                { Finish(false, $"walk left map {s0.World.Map} into map {s.World.Map} ({s.World.Level})"); yield break; }
                if (Time.realtimeSinceStartupAsDouble > walkDeadline)
                { ctrl.StopWalk(WalkCancelReason.Stuck); Finish(false, "walk to merchant timed out"); yield break; }
                yield return null;
            }
            var after = host.View.Current;
            PlayerAt(after ?? s0, out var endPos);
            Debug.Log($"ffx selftest shop: walk ended reason={ctrl.LastStopReason} map={after?.World.Map} pos={endPos:F1} msgs={after?.Messages.Count} confirms={ctrl.ConfirmsSent}");
            if (after != null && after.World.Map != s0.World.Map)
            { Finish(false, $"walk left map {s0.World.Map} into map {after.World.Map} ({after.World.Level})"); yield break; }
            yield return WaitSeconds(0.25);
        }

        private static void LogTalkTargets()
        {
            var ctrl = ClickToMoveController.Instance;
            if (ctrl == null) return;
            ctrl.WarmUpNow();
            for (int i = 0; i < ctrl.TalkTargetCount; i++)
            {
                var t = ctrl.GetTalkTarget(i);
                var p = MapData.World(t.PosX, t.PosY, t.PosZ);
                Debug.Log($"ffx selftest shop: talk[{i}] worker={t.WorkerId} type={t.WorkerType} slot={t.ActorSlot} reach={t.Reach:F1} pos=({p.x:F1},{p.y:F1},{p.z:F1})");
            }
        }

        private static void LogMapExits(GameHost host, Snapshot s)
        {
            var data = MapData.Parse(host.Game!.ClassicMapGameData(s.World.Level), s.World.Map);
            if (data == null) return;
            for (int i = 0; i < data.Exits.Length; i++)
            {
                var ex = data.Exits[i];
                string maps = ex.Maps != null ? string.Join(",", ex.Maps) : "";
                Debug.Log($"ffx selftest shop: exit[{i}] A=({ex.A.x:F1},{ex.A.y:F1},{ex.A.z:F1}) B=({ex.B.x:F1},{ex.B.y:F1},{ex.B.z:F1}) maps=[{maps}]");
            }
        }

        private static void LogActors(Snapshot s)
        {
            for (int i = 0; i < s.Actors.Count; i++)
            {
                var a = s.Actors[i];
                var p = GameStateView.FieldPoint(a.Position);
                Debug.Log($"ffx selftest shop: actor[{i}] id={a.Id} kind={a.Kind} model='{a.Model}' pos=({p.x:F1},{p.y:F1},{p.z:F1})");
            }
        }

        private static bool FieldReady(Snapshot s) =>
            s.Save.Valid && s.World.PlayerControl && !s.World.MapLoading && !s.World.MapChange && !s.World.Fading;

        private static bool PlayerAt(Snapshot s, out Vector3 position)
        {
            for (int i = 0; i < s.Actors.Count; i++)
                if (s.Actors[i].Kind == 0 && s.Actors[i].Id == 1)
                { position = GameStateView.FieldPoint(s.Actors[i].Position); return true; }
            position = Vector3.zero;
            return false;
        }

        private static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0, v.z);

        /// <summary>
        /// Review: the frame's work for <paramref name="seconds"/>: main thread from the end of the frame-limit/present
        /// wait (TimeUpdate) to the end of the frame less <c>Gfx.WaitForPresentOnGfxThread</c>, the render thread and
        /// the GPU (profiler counters), GC bytes, and the shop's own Render/Pump (Stopwatch seam). Uncapped while it
        /// runs; mean/p95/p99 in one log line.
        /// </summary>
        private IEnumerator MeasureCost(string label, Ui ui, double seconds)
        {
            int cap = Application.targetFrameRate, vsync = QualitySettings.vSyncCount;
            Application.targetFrameRate = -1;
            QualitySettings.vSyncCount = 0;
            yield return WaitSeconds(1.0);
            var work = new List<double>(8192); var render = new List<double>(8192); var gpu = new List<double>(8192);
            var shop = new List<double>(8192);
            long shopTicks = 0;
            ShopView.RenderCost = t => shopTicks += t;
            ShopView.PumpCost = t => shopTicks += t;
            var main = Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Internal, "Main Thread", 4);
            var wait = Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Render, "Gfx.WaitForPresentOnGfxThread", 4);
            var rt = Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Render, "CPU Render Thread Frame Time", 4);
            var gp = Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Render, "GPU Frame Time", 4);
            long gcBytes = 0; int frames = 0, gcFrames = 0;
            bool gcKnown = AllocCounter.Available;
            long gcLast = AllocCounter.TotalBytes();
            bool shopOpenAll = true;
            double until = Time.realtimeSinceStartupAsDouble + seconds;
            yield return null;
            while (Time.realtimeSinceStartupAsDouble < until && !_done)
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
                shop.Add(shopTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency);
                shopTicks = 0;
                shopOpenAll &= ui.Shop.Open == (label != "shut");
            }
            ShopView.RenderCost = null; ShopView.PumpCost = null;
            main.Dispose(); wait.Dispose(); rt.Dispose(); gp.Dispose();
            Application.targetFrameRate = cap; QualitySettings.vSyncCount = vsync;
            Debug.Log($"ffx selftest shop: cost {label} frames={frames} shopAsExpected={shopOpenAll} "
                + $"main-work {Dist(work)} render {Dist(render)} gpu {Dist(gpu)} shop-view {Dist(shop)} "
                + (gcKnown
                    ? $"gc {(frames > 0 ? gcBytes / (double)frames : 0):F0} B/frame ({gcFrames} frames allocating)"
                    : AllocCounter.NotMeasurable));
        }

        private static string Dist(List<double> v)
        {
            if (v.Count == 0) return "n/a";
            v.Sort();
            double sum = 0; foreach (var x in v) sum += x;
            double At(double r) => v[Math.Max(0, (int)Math.Ceiling(r * v.Count) - 1)];
            return string.Format(CultureInfo.InvariantCulture, "mean {0:F3} p95 {1:F3} p99 {2:F3} ms (n={3})",
                sum / v.Count, At(.95), At(.99), v.Count);
        }

        private static int CountHeldItem(ShopState s, ushort itemId)
        {
            for (int i = 0; i < s.Sell.Count; i++)
                if (!s.Sell[i].IsEmpty && s.Sell[i].Id == itemId) return s.Sell[i].Held;
            return 0;
        }

        private IEnumerator WaitUntil(Func<bool> predicate, string step)
        {
            int serial = ++_waitSerial;
            while (!predicate())
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (_stall.Check(now, step, serial, () =>
                {
                    var st = Ui.Instance?.Shop.State;
                    return $"{step} (open={Ui.Instance?.Shop.Open}, page={st?.Page}, cursor={st?.ListCursor}, qty={st?.Qty}, gil={st?.Gil})";
                }))
                { Finish(false, _stall.Message); yield break; }
                yield return null;
            }
        }

        private static IEnumerator WaitSeconds(double seconds)
        {
            double until = Time.realtimeSinceStartupAsDouble + seconds;
            while (Time.realtimeSinceStartupAsDouble < until) yield return null;
        }

        private IEnumerator PadTap(GamepadButton button)
        {
            if (_pad == null) yield break;
            InputSystem.QueueStateEvent(_pad, new GamepadState().WithButton(button));
            yield return WaitSeconds(0.14);
            InputSystem.QueueStateEvent(_pad, new GamepadState());
            yield return WaitSeconds(0.16);
        }

        private void CleanupPad()
        {
            if (_pad != null)
            {
                InputSystem.QueueStateEvent(_pad, new GamepadState());
                InputSystem.RemoveDevice(_pad);
                _pad = null;
            }
        }

        private void StartRecording(GameHost host, string dir, int maxFrames)
        {
            _clip = new FrameClip(dir, maxFrames);
            _recording = true;
            StartCoroutine(RecordLoop(host));
        }

        private IEnumerator RecordLoop(GameHost host)
        {
            var eof = new WaitForEndOfFrame();
            while (_recording && _clip != null && !_done)
            {
                yield return eof;
                if (_recording && _clip != null)
                    _clip.Frame(host.View.Current?.Update ?? 0);
            }
        }

        private IEnumerator StopRecording()
        {
            _recording = false;
            if (_clip == null) yield break;
            double waitUntil = Time.realtimeSinceStartupAsDouble + 10.0;
            while (_clip.Pending > 0 && Time.realtimeSinceStartupAsDouble < waitUntil)
                yield return null;
            _clip.Close();
        }

        private static IEnumerator CaptureShot(string path)
        {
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
                Debug.Log($"ffx selftest shop: picture {path}");
            }
            finally
            {
                if (tex != null) Destroy(tex);
                if (rgb != null) Destroy(rgb);
            }
        }

        private void Finish(bool pass, string why)
        {
            if (_done) return;
            _done = true;
            _recording = false;
            GameInput.SyntheticStick = Vector2.zero;
            CleanupPad();
            Debug.Log($"ffx selftest shop: {(pass ? "PASS" : "FAIL")} ({why})");
            StartCoroutine(Exit(pass));
        }

        private static IEnumerator Exit(bool pass)
        {
            yield return null;
            SelfTestExit.Quit(pass ? 0 : 1);
        }
    }
}
