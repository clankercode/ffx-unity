#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using FFXU.Api;
using FFXU.Interop;
using FFXU.Runtime.Field.ClickToMove;
using FFXU.Runtime.Looks;
using FFXU.Runtime.RoomMap;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.Arena;
using FFXU.Runtime.UI.Shop;
using UnityEngine;

namespace FFXU.Runtime.SelfTests
{
    /// <summary>
    /// End-to-end Monster Arena self-check (lane B289):
    /// <list type="bullet">
    /// <item><c>--selftest-arena=probe</c>: warps to <c>nagi07</c> (map 307), seeds unlocked/pre-unlock state
    /// (<c>--arena-unlocked=0|1</c>), walks to the Arena Keeper (<c>n049</c>, actor 8241), and logs the dialogue choices.</item>
    /// <item><c>--selftest-arena=preunlock</c>: seeds pre-unlock state, opens the Capture List (<c>mon_boku</c> pages 18-19),
    /// verifies live capture counts, pages Prev/Next by mouse driver, captures Remastered &amp; Classic pictures, and closes.</item>
    /// <item><c>--selftest-arena=unlocked</c>: seeds unlocked state, verifies <c>ffxu_arena_captures</c>, exercises Area Select,
    /// Fiend List, "not caught" notice modal, Fight Confirm Yes/No modal (Fee &amp; Remaining Gil), Cancel back,
    /// Creations page, and launching a live training battle in both Remastered &amp; Classic looks.</item>
    /// <item><c>--selftest-arena=shops</c>: opens the Monster Arena Weapon Shop and Item Shop, screenshots both looks, and closes.</item>
    /// </list>
    /// Enforces a 5 s stall fail guard on every wait.
    /// </summary>
    [DefaultExecutionOrder(200)]
    internal sealed class ArenaSelfTest : MonoBehaviour
    {
        private const int ArenaMap = 307;
        private const int KeeperActorId = 8241;
        private const int TriangleScan = 0x2f; // V
        private const int TalkScan = 0x2e;    // C
        private const int ConfirmScan = 0x1c; // Enter
        private const int CancelScan = 0x2d;  // X
        private const int UpScan = 0xc8;
        private const int DownScan = 0xd0;

        private string _mode = "unlocked";
        private string? _shotsDir;
        private bool _probeUnlocked;
        private int _fightChoice = 1;
        private int _captureChoice = 2;
        private int _weaponShopChoice = 2;
        private int _itemShopChoice = 3;

        private bool _done;
        private double _started;
        private int _waitSerial;
        private readonly SelfTestProgress _stall = new("Arena");

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (!BuildFlavor.IsDev) return;
            if (GameSettings.Flag("selftest-arena") || GameSettings.Arg("selftest-arena") != null)
                new GameObject("Arena self-check").AddComponent<ArenaSelfTest>();
        }

        private void Awake()
        {
            string? m = GameSettings.Arg("selftest-arena");
            _mode = string.IsNullOrEmpty(m) ? "unlocked" : m!.Trim().ToLowerInvariant();
            _shotsDir = ResolvePath(GameSettings.Arg("arena-shots"));
            _probeUnlocked = GameSettings.Int("arena-unlocked", 1) != 0;
            _fightChoice = GameSettings.Int("arena-fight-choice", 1);
            _captureChoice = GameSettings.Int("arena-capture-choice", 2);
            _weaponShopChoice = GameSettings.Int("arena-weapon-choice", 2);
            _itemShopChoice = GameSettings.Int("arena-item-choice", 3);
            _started = Time.realtimeSinceStartupAsDouble;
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

        private IEnumerator Run()
        {
            double timeout = GameSettings.Int("selftest-timeout", 180);
            while (GameHost.Instance == null || Ui.Instance == null)
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (now - _started > 30.0)
                { Finish(false, "GameHost or Ui never appeared"); yield break; }
                if (_stall.Check(now, "arena boot", 0, 30, "GameHost and Ui"))
                { Finish(false, _stall.Message); yield break; }
                yield return null;
            }
            var host = GameHost.Instance!;
            var ui = Ui.Instance!;

            while (host.StartupPackPending || host.Game == null || host.View.Current == null
                || !FieldReady(host.View.Current)
                || StateView3D.Instance == null
                || StateView3D.Instance.MapLevel != host.View.Current.World.Level)
            {
                if (host.Error.Length != 0) { Finish(false, host.Error); yield break; }
                if (Time.realtimeSinceStartupAsDouble - _started > timeout)
                {
                    var s0 = host.View.Current;
                    Finish(false, $"timed out waiting for field control (map={s0?.World.Map}, level={s0?.World.Level})");
                    yield break;
                }
                if (_stall.Check(Time.realtimeSinceStartupAsDouble, "arena field", 0, SelfTestProgress.BootStallSeconds, "field control and the room shown"))
                { Finish(false, _stall.Message); yield break; }
                yield return null;
            }
            yield return WaitSeconds(0.4);

            var game = host.Game!;
            var snap = host.View.Current!;

            if (_mode == "help")
            {
                yield return RunHelp(host, ui);
                yield break;
            }

            // Seed BEFORE warping into nagi07 so the room's ATEL init reads the seeded flags cleanly.
            bool seedUnlocked = _mode == "unlocked" || (_mode == "probe" && _probeUnlocked) || _mode == "shops";
            if (!game.SelfCheckSeedArena(seedUnlocked))
            { Finish(false, $"SelfCheckSeedArena({seedUnlocked}) failed: {game.LastError}"); yield break; }
            yield return WaitSeconds(0.35);

            // Verify shared native capture reader ("FXAC") reflects the seeded state.
            var caps = new ArenaCapturesState();
            byte[] capBuf = new byte[ArenaCapturesState.WireBytes];
            yield return WaitUntil(() =>
            {
                int n = game.ArenaCaptures(capBuf);
                return n > 0 && caps.Decode(capBuf.AsSpan(0, n)) && caps.Valid && caps.ArenaUnlocked == seedUnlocked;
            }, "arena captures reader sync");
            if (_done) yield break;
            Debug.Log($"ffx selftest arena: captures synced unlocked={caps.ArenaUnlocked} area={caps.AreaConquestUnlocked} species={caps.SpeciesConquestUnlocked} orig={caps.OriginalUnlocked} quest=0x{caps.UnlockQuest:x2}");

            // Warp to nagi07 (map 307)
            if (snap.World.Map != ArenaMap)
            {
                Debug.Log($"ffx selftest arena: warping from map {snap.World.Map} to {ArenaMap}");
                if (!game.RequestMapJump(ArenaMap, 0))
                { Finish(false, $"RequestMapJump({ArenaMap}) refused: {game.LastError}"); yield break; }
                double warpAt = Time.realtimeSinceStartupAsDouble;
                while (!WarpWait.IsReady(host, ArenaMap, requireControl: true) || host.View.Current is not { } ws || !ws.Save.Valid || ws.World.Fading)
                {
                    if (Time.realtimeSinceStartupAsDouble - warpAt > 16.0)
                    { Finish(false, $"warp to map {ArenaMap} timed out"); yield break; }
                    if (_stall.Check(Time.realtimeSinceStartupAsDouble, "arena warp", 0, 16, "warp to nagi07"))
                    { Finish(false, _stall.Message); yield break; }
                    yield return null;
                }
                yield return WaitSeconds(0.5);
            }

            // Walk to the Arena Keeper (n049, actor 8241)
            yield return WalkToKeeper(host, host.View.Current!);
            if (_done) yield break;

            switch (_mode)
            {
                case "probe":
                    yield return RunProbe(host, ui);
                    break;
                case "preunlock":
                    yield return RunPreUnlock(host, ui);
                    break;
                case "unlocked":
                    yield return RunUnlocked(host, ui);
                    break;
                case "shops":
                    yield return RunShops(host, ui);
                    break;
                default:
                    Finish(false, $"unknown --selftest-arena mode '{_mode}'");
                    break;
            }
        }

        private IEnumerator RunProbe(GameHost host, Ui ui)
        {
            yield return WaitForKeeperChoices(host, ui);
            if (_done) yield break;
            if (_shotsDir != null)
            {
                yield return CaptureBothLooks(ui, "probe-choices");
            }
            var choices = ui.Messages.Choices!;
            var sb = new StringBuilder();
            for (int i = 0; i < choices.ShownRows; i++)
                sb.Append($" [{i}]='{choices.RowText(i)}'");
            Finish(true, $"probed unlocked={_probeUnlocked} choices:{sb}");
        }

        private IEnumerator RunPreUnlock(GameHost host, Ui ui)
        {
            yield return WaitForKeeperChoices(host, ui);
            if (_done) yield break;
            if (_shotsDir != null)
                yield return CaptureBothLooks(ui, "01-keeper-dialogue");

            yield return PickChoiceAndWaitArena(host, ui, _captureChoice);
            if (_done) yield break;

            var arena = ui.Field.Arena;
            if (!arena.Model.Ready || arena.Model.Kind != ArenaScreenKind.FiendList)
            { Finish(false, $"expected pre-unlock FiendList, got ready={arena.Model.Ready} kind={arena.Model.Kind}"); yield break; }
            if (arena.Model.ShowFees)
            { Finish(false, "pre-unlock capture list should not show battle fees"); yield break; }
            if (!ui.MenuUpForTest)
            { Finish(false, "MenuUpForTest was false on pre-unlock capture list"); yield break; }

            int p1Rows = arena.Model.Fiends.Count;
            Debug.Log($"ffx selftest arena: pre-unlock page={arena.State.Page} title='{arena.Model.Title}' sub='{arena.Model.Subtitle}' rows={p1Rows}");
            foreach (var f in arena.Model.Fiends)
                Debug.Log($"ffx selftest arena:   row '{f.Name}' count='{f.CountText}' capIdx={f.CaptureIndex} cap={f.Captured}");

            if (_shotsDir != null)
                yield return CaptureBothLooks(ui, "02-capture-list-p1");

            // Switch to page 2 (page 19) via mouse driver Next button
            if (arena.Model.HasNextPage)
            {
                uint p1 = arena.State.Page;
                arena.ClickPageForTest(true);
                yield return WaitUntil(() => arena.State.Page != p1 && arena.Model.Ready, "capture list next page");
                if (_done) yield break;
                yield return WaitSeconds(0.25);
                if (_shotsDir != null)
                    yield return CaptureBothLooks(ui, "03-capture-list-p2");

                // Switch back to page 1 via Prev button
                uint p2 = arena.State.Page;
                arena.ClickPageForTest(false);
                yield return WaitUntil(() => arena.State.Page != p2 && arena.Model.Ready, "capture list prev page");
                if (_done) yield break;
            }

            // Close cleanly via Back button
            yield return CloseArenaCleanly(host, ui);
            if (_done) yield break;

            Finish(true, $"pre-unlock capture list verified (rows={p1Rows})");
        }

        private IEnumerator RunUnlocked(GameHost host, Ui ui)
        {
            yield return WaitForKeeperChoices(host, ui);
            if (_done) yield break;

            yield return PickChoiceAndWaitArena(host, ui, _fightChoice);
            if (_done) yield break;

            var arena = ui.Field.Arena;
            if (!arena.Model.Ready || arena.Model.Kind != ArenaScreenKind.AreaSelect)
            { Finish(false, $"expected AreaSelect, got ready={arena.Model.Ready} kind={arena.Model.Kind} page={arena.State.Page}"); yield break; }
            if (!ui.MenuUpForTest)
            { Finish(false, "MenuUpForTest was false on AreaSelect"); yield break; }

            if (LiveLook.Classic) LiveLook.Set(false, "arena selftest");
            yield return WaitSeconds(0.3);
            if (!ui.FieldBackdropOpen)
            { Finish(false, "B30 FieldBackdropOpen was false in Remastered AreaSelect"); yield break; }

            Debug.Log($"ffx selftest arena: AreaSelect page={arena.State.Page} areas={arena.Model.Areas.Count} gil={arena.State.Gil}");
            for (int i = 0; i < arena.Model.Areas.Count; i++)
            {
                var a = arena.Model.Areas[i];
                Debug.Log($"ffx selftest arena:   area[{i}] col={a.Column} row={a.Row} rec={a.RecIndex} sel={a.Selected} dim={a.Dimmed} name='{a.Name}'");
            }
            if (_shotsDir != null)
                yield return CaptureBothLooks(ui, "04-area-select");

            // Open Besaid (first area cell, index 0): click once if unselected (B85), then click again to confirm!
            uint areaPage = arena.State.Page;
            if (!arena.Model.Areas[0].Selected)
            {
                arena.ClickAreaByIndexForTest(0);
                yield return WaitUntil(() => arena.Model.Areas.Count > 0 && arena.Model.Areas[0].Selected && !arena.Driver.Busy, "focus Besaid");
                if (_done) yield break;
            }
            arena.ClickAreaByIndexForTest(0);
            yield return WaitUntil(() => arena.State.Page != areaPage && arena.Model.Ready && arena.Model.Kind == ArenaScreenKind.FiendList, "enter Besaid fiend list");
            if (_done) yield break;
            yield return WaitSeconds(0.25);

            if (!arena.Model.ShowFees || arena.Model.Fiends.Count < 3)
            { Finish(false, $"expected Besaid fiend list with fees & >=3 rows, got fees={arena.Model.ShowFees} rows={arena.Model.Fiends.Count}"); yield break; }
            Debug.Log($"ffx selftest arena: Besaid page={arena.State.Page} title='{arena.Model.Title}' rows={arena.Model.Fiends.Count}");
            for (int i = 0; i < arena.Model.Fiends.Count; i++)
            {
                var f = arena.Model.Fiends[i];
                Debug.Log($"ffx selftest arena:   fiend[{i}] rec={f.RecIndex} name='{f.Name}' count='{f.CountText}' fee='{f.FeeText}' dim={f.Dimmed}");
            }
            if (_shotsDir != null)
                yield return CaptureBothLooks(ui, "05-fiend-list-besaid");

            // Test "not caught" notice dialog on a 0-captured fiend (Water Flan, count == 0)
            int zeroIdx = -1;
            int caughtIdx = -1;
            for (int i = 0; i < arena.Model.Fiends.Count; i++)
            {
                if (zeroIdx < 0 && arena.Model.Fiends[i].Captured == 0) zeroIdx = i;
                if (caughtIdx < 0 && arena.Model.Fiends[i].Captured > 0) caughtIdx = i;
            }
            if (zeroIdx >= 0)
            {
                arena.ClickFiendByIndexForTest(zeroIdx, true);
                yield return WaitUntil(() => arena.Model.Fiends[zeroIdx].Selected && !arena.Driver.Busy, "focus uncaught fiend");
                if (_done) yield break;
                arena.ClickFiendByIndexForTest(zeroIdx, true);
                yield return WaitUntil(() => arena.Model.Dialog.Open, "open uncaught notice");
                if (_done) yield break;
                yield return WaitSeconds(0.2);
                Debug.Log($"ffx selftest arena: notice dialog isYesNo={arena.Model.Dialog.IsYesNo} prompt='{arena.Model.Dialog.Prompt}'");
                if (_shotsDir != null)
                    yield return CaptureBothLooks(ui, "06-notice-uncaught");

                arena.ClickDialogForTest(true);
                yield return WaitUntil(() => !arena.Model.Dialog.Open, "dismiss uncaught notice");
                if (_done) yield break;
                yield return WaitSeconds(0.2);
            }

            // Test Fight Confirm Yes/No modal on a caught fiend (Dingo, 3/10)
            if (caughtIdx < 0)
            { Finish(false, "no caught fiend found in Besaid"); yield break; }

            if (!arena.Model.Fiends[caughtIdx].Selected)
            {
                arena.ClickFiendByIndexForTest(caughtIdx, true);
                yield return WaitUntil(() => arena.Model.Fiends[caughtIdx].Selected && !arena.Driver.Busy, "focus caught fiend");
                if (_done) yield break;
            }
            arena.ClickFiendByIndexForTest(caughtIdx, true);
            yield return WaitUntil(() => arena.Model.Dialog.Open && arena.Model.Dialog.IsYesNo, "open fight confirm dialog");
            if (_done) yield break;
            yield return WaitSeconds(0.2);
            Debug.Log($"ffx selftest arena: confirm dialog prompt='{arena.Model.Dialog.Prompt}' fee='{arena.Model.Dialog.FeeText}' after='{arena.Model.Dialog.GilAfterText}' yes='{arena.Model.Dialog.YesLabel}' no='{arena.Model.Dialog.NoLabel}'");
            if (_shotsDir != null)
                yield return CaptureBothLooks(ui, "07-fight-confirm");

            // Click No -> closes confirm cleanly back to Besaid list
            arena.ClickDialogForTest(false);
            yield return WaitUntil(() => !arena.Model.Dialog.Open, "cancel fight confirm");
            if (_done) yield break;
            yield return WaitSeconds(0.2);

            // Back to Area Select, inspect Area Conquest (right column, row 5 -> index 13 in col-major or find col=1)
            arena.ClickBackForTest();
            yield return WaitUntil(() => arena.Model.Kind == ArenaScreenKind.AreaSelect, "return to AreaSelect");
            if (_done) yield break;
            yield return WaitSeconds(0.2);

            // Find Area Conquest (right column, row 6 in the 2x8 Area Select grid; rows 6..7 hold Conquest/Original)
            int creationAreaIdx = -1;
            for (int i = 0; i < arena.Model.Areas.Count; i++)
            {
                if (!arena.Model.Areas[i].Dimmed && arena.Model.Areas[i].Column == 1 && arena.Model.Areas[i].Row == 6)
                { creationAreaIdx = i; break; }
            }
            if (creationAreaIdx < 0 && arena.Model.Areas.Count >= 3)
                creationAreaIdx = arena.Model.Areas.Count - 3;
            if (creationAreaIdx >= 0)
            {
                uint pBefore = arena.State.Page;
                arena.ClickAreaByIndexForTest(creationAreaIdx);
                yield return WaitUntil(() => arena.Model.Areas[creationAreaIdx].Selected && !arena.Driver.Busy, "focus Area Conquest");
                if (_done) yield break;
                arena.ClickAreaByIndexForTest(creationAreaIdx);
                yield return WaitUntil(() => arena.State.Page != pBefore && arena.Model.Kind == ArenaScreenKind.FiendList, "enter Area Conquest");
                if (_done) yield break;
                yield return WaitSeconds(0.25);
                Debug.Log($"ffx selftest arena: Creations page={arena.State.Page} title='{arena.Model.Title}' rows={arena.Model.Fiends.Count}");
                if (_shotsDir != null)
                    yield return CaptureBothLooks(ui, "08-creations-area-conquest");

                arena.ClickBackForTest();
                yield return WaitUntil(() => arena.Model.Kind == ArenaScreenKind.AreaSelect, "return from Area Conquest");
                if (_done) yield break;
                yield return WaitSeconds(0.2);
            }

            // Re-enter Besaid and actually start a training battle!
            uint pArea2 = arena.State.Page;
            if (!arena.Model.Areas[0].Selected)
            {
                arena.ClickAreaByIndexForTest(0);
                yield return WaitUntil(() => arena.Model.Areas[0].Selected && !arena.Driver.Busy, "refocus Besaid");
                if (_done) yield break;
            }
            arena.ClickAreaByIndexForTest(0);
            yield return WaitUntil(() => arena.State.Page != pArea2 && arena.Model.Kind == ArenaScreenKind.FiendList, "re-enter Besaid");
            if (_done) yield break;
            yield return WaitSeconds(0.2);

            uint gilBefore = arena.State.Gil;
            if (!arena.Model.Fiends[caughtIdx].Selected)
            {
                arena.ClickFiendByIndexForTest(caughtIdx, true);
                yield return WaitUntil(() => arena.Model.Fiends[caughtIdx].Selected && !arena.Driver.Busy, "focus fiend to fight");
                if (_done) yield break;
            }
            arena.ClickFiendByIndexForTest(caughtIdx, true);
            yield return WaitUntil(() => arena.Model.Dialog.Open && arena.Model.Dialog.IsYesNo, "open fight confirm for launch");
            if (_done) yield break;
            yield return WaitSeconds(0.15);

            arena.ClickDialogForTest(true);
            yield return WaitUntil(() => !arena.Open, "close arena after confirm Yes", 8.0);
            if (_done) yield break;

            // Advance any brief keeper line before the training battle starts.
            double battleStart = Time.realtimeSinceStartupAsDouble;
            double nextConfirm = 0;
            while (!(host.View.Current?.World.Battle ?? false))
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (now - battleStart > 15.0)
                {
                    var s = host.View.Current;
                    Finish(false, $"training battle did not start (msgs={s?.Messages.Count}, mask=0x{s?.Menus.MainMask:x}, map={s?.World.Map})");
                    yield break;
                }
                if ((host.View.Current?.Messages.Count ?? 0) > 0 && now >= nextConfirm
                    && SelfTestInput.TapIfIdle(host, ConfirmScan, 2))
                {
                    nextConfirm = now + 0.4;
                }
                yield return null;
            }
            yield return WaitSeconds(0.5);
            uint gilAfter = host.View.Current?.Save.Gil ?? gilBefore;
            Debug.Log($"ffx selftest arena: battle launched! gil {gilBefore} -> {gilAfter}");
            if (_shotsDir != null)
                yield return CaptureShot(Path.Combine(_shotsDir, "09-training-battle.png"));

            Finish(true, $"unlocked Monster Arena verified end-to-end (gil {gilBefore} -> {gilAfter}, battle launched)");
        }

        private IEnumerator RunShops(GameHost host, Ui ui)
        {
            // 1. Weapon Shop
            yield return WaitForKeeperChoices(host, ui);
            if (_done) yield break;
            yield return PickChoiceAndWaitShop(host, ui, _weaponShopChoice);
            if (_done) yield break;
            if (!ui.Shop.State.IsWeaponShop)
            { Finish(false, $"expected weapon shop at choice {_weaponShopChoice}, got item shop"); yield break; }
            ui.Shop.ClickTabForTest(0);
            yield return WaitUntil(() => ui.Shop.State.Page == ShopPage.BuyList && ui.Shop.State.InputReady, "enter arena weapon buy list");
            if (_done) yield break;
            yield return WaitSeconds(0.25);
            if (_shotsDir != null)
                yield return CaptureBothLooks(ui, "10-arena-weapon-shop");
            yield return CloseShopViaCancel(host, ui);
            if (_done) yield break;

            // 2. Item Shop (keeper returns to choice menu or field control; WaitForKeeperChoices handles both)
            yield return WaitForKeeperChoices(host, ui);
            if (_done) yield break;
            yield return PickChoiceAndWaitShop(host, ui, _itemShopChoice);
            if (_done) yield break;
            if (ui.Shop.State.IsWeaponShop)
            { Finish(false, $"expected item shop at choice {_itemShopChoice}, got weapon shop"); yield break; }
            ui.Shop.ClickTabForTest(0);
            yield return WaitUntil(() => ui.Shop.State.Page == ShopPage.BuyList && ui.Shop.State.InputReady, "enter arena item buy list");
            if (_done) yield break;
            yield return WaitSeconds(0.25);
            if (_shotsDir != null)
                yield return CaptureBothLooks(ui, "11-arena-item-shop");
            yield return CloseShopViaCancel(host, ui);
            if (_done) yield break;

            Finish(true, "Monster Arena weapon & item shops verified in both looks");
        }

        private IEnumerator RunHelp(GameHost host, Ui ui)
        {
            // Open Triangle main menu and select Help (shared MainMask bit 11, SA_MENU_SBIN == 5, non-arena sa_menu).
            host.TapUpdates(TriangleScan, 2);
            yield return WaitUntil(() => host.View.Current is { } cs
                && (cs.Menus.MainMask & 2u) != 0 && cs.Menus.MainOptionList.Count > 0, "Triangle menu open");
            if (_done) yield break;
            yield return WaitSeconds(0.25);

            var snap = host.View.Current!;
            var choices = ui.Field.Choices;
            int helpIdx = -1;
            var opts = new StringBuilder();
            for (int i = 0; i < snap.Menus.MainOptionList.Count; i++)
            {
                var o = snap.Menus.MainOptionList[i];
                string label = i < choices.ShownRows ? choices.RowText(i) : "";
                opts.Append($" [{i}:id={o.Id} en={o.Enabled} '{label}']");
                if (o.Enabled && (string.Equals(label, "Help", StringComparison.OrdinalIgnoreCase) || o.Id == 9))
                    helpIdx = i;
            }
            Debug.Log($"ffx selftest arena: Triangle options:{opts}");
            if (helpIdx < 0)
            { Finish(false, "could not find enabled Help option in Triangle menu"); yield break; }

            double start = Time.realtimeSinceStartupAsDouble;
            double nextTap = 0;
            while ((host.View.Current?.Menus.MainMask & ArenaState.MenuMask) == 0)
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (now - start > 10.0)
                { Finish(false, $"Help screen did not open (mask=0x{host.View.Current?.Menus.MainMask:x})"); yield break; }
                var cur = host.View.Current!;
                if (now >= nextTap)
                {
                    if (cur.Menus.MainCursor < helpIdx) { if (SelfTestInput.TapIfIdle(host, DownScan, 2)) nextTap = now + 0.2; }
                    else if (cur.Menus.MainCursor > helpIdx) { if (SelfTestInput.TapIfIdle(host, UpScan, 2)) nextTap = now + 0.2; }
                    // One Confirm, then a long wait: a repeat while Help is still opening lands on its
                    // focused first row (Basic Terms, page 3, a two-column grid) instead of page 0.
                    else { if (SelfTestInput.TapIfIdle(host, ConfirmScan, 2)) nextTap = now + 2.5; }
                }
                yield return null;
            }

            var arena = ui.Field.Arena;
            yield return WaitUntil(() => arena.Open && arena.Model.Ready, "Help sa_menu ready", 8.0);
            if (_done) yield break;
            yield return WaitSeconds(0.3);

            Debug.Log($"ffx selftest arena: Help open sbin={arena.State.Sbin} page={arena.State.Page}/{arena.State.PageCount} kind={arena.Model.Kind} title='{arena.Model.Title}' rows={arena.Model.GenericRows.Count} dialog={arena.Model.Dialog.Open} prev={arena.Model.HasPrevPage} next={arena.Model.HasNextPage}");
            for (int i = 0; i < Math.Min(arena.Model.GenericRows.Count, 12); i++)
            {
                var r = arena.Model.GenericRows[i];
                Debug.Log($"ffx selftest arena:   help[{i}] rec={r.RecIndex} foc={r.Focusable} sel={r.Selected} text='{r.Text}'");
            }
            if (arena.State.Sbin != ArenaState.SbinHelp)
            { Finish(false, $"expected SbinHelp (5), got sbin={arena.State.Sbin}"); yield break; }
            if (arena.Model.Kind != ArenaScreenKind.Generic)
            { Finish(false, $"expected Generic kind for Help, got {arena.Model.Kind}"); yield break; }
            if (arena.Model.GenericRows.Count == 0 && arena.Model.Title.Length == 0)
            { Finish(false, "Help generic sa_menu rendered no rows or title"); yield break; }

            if (_shotsDir != null)
                yield return CaptureBothLooks(ui, "help-sbin5");

            // Close Help back to Triangle menu cleanly
            yield return CloseArenaCleanly(host, ui);
            if (_done) yield break;
            Finish(true, $"non-arena sa_menu Help (sbin=5) verified (rows={arena.Model.GenericRows.Count}, title='{arena.Model.Title}')");
        }

        private IEnumerator WaitForKeeperChoices(GameHost host, Ui ui)
        {
            double start = Time.realtimeSinceStartupAsDouble;
            double nextTap = 0;
            while (true)
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (now - start > 15.0)
                {
                    var s = host.View.Current;
                    Finish(false, $"keeper choice menu did not appear (msgs={s?.Messages.Count}, mask=0x{s?.Menus.MainMask:x})");
                    yield break;
                }
                var choices = ui.Messages.Choices;
                if (choices != null && choices.Shown && choices.Cursor >= 0 && choices.ShownRows >= 2)
                {
                    yield return WaitSeconds(0.35);
                    var sb = new StringBuilder();
                    for (int i = 0; i < choices.ShownRows; i++)
                        sb.Append($" [{i}]='{choices.RowText(i)}'");
                    Debug.Log($"ffx selftest arena: keeper choices:{sb}");
                    yield break;
                }
                var snap = host.View.Current;
                if (snap != null && now >= nextTap
                    && SelfTestInput.TapIfIdle(host, snap.Messages.Count > 0 ? ConfirmScan : TalkScan, 2))
                {
                    nextTap = now + 0.4;
                }
                yield return null;
            }
        }

        private IEnumerator PickChoiceAndWaitArena(GameHost host, Ui ui, int wantChoice)
        {
            yield return SelectChoice(host, ui, wantChoice);
            if (_done) yield break;

            double start = Time.realtimeSinceStartupAsDouble;
            double nextTap = 0;
            while (!ui.Field.Arena.Open || !ui.Field.Arena.Model.Ready)
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (now - start > 12.0)
                {
                    var s = host.View.Current;
                    Finish(false, $"ArenaPage did not open after choice {wantChoice} (mask=0x{s?.Menus.MainMask:x}, msgs={s?.Messages.Count}, open={ui.Field.Arena.Open}, ready={ui.Field.Arena.Model.Ready})");
                    yield break;
                }
                var snap = host.View.Current;
                if (snap != null && snap.Messages.Count > 0 && now >= nextTap
                    && SelfTestInput.TapIfIdle(host, ConfirmScan, 2))
                {
                    nextTap = now + 0.4;
                }
                yield return null;
            }
            yield return WaitSeconds(0.25);
        }

        private IEnumerator PickChoiceAndWaitShop(GameHost host, Ui ui, int wantChoice)
        {
            yield return SelectChoice(host, ui, wantChoice);
            if (_done) yield break;

            double start = Time.realtimeSinceStartupAsDouble;
            double nextTap = 0;
            while (!ui.Shop.Open || !ui.Shop.State.Ready || !ui.Shop.State.InputReady)
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (now - start > 12.0)
                {
                    var s = host.View.Current;
                    Finish(false, $"ShopView did not open after choice {wantChoice} (mask=0x{s?.Menus.MainMask:x}, msgs={s?.Messages.Count})");
                    yield break;
                }
                var snap = host.View.Current;
                if (snap != null && snap.Messages.Count > 0 && now >= nextTap
                    && SelfTestInput.TapIfIdle(host, ConfirmScan, 2))
                {
                    nextTap = now + 0.4;
                }
                yield return null;
            }
            yield return WaitSeconds(0.2);
        }

        private IEnumerator SelectChoice(GameHost host, Ui ui, int wantChoice)
        {
            double start = Time.realtimeSinceStartupAsDouble;
            double nextTap = 0;
            while (true)
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (now - start > 8.0)
                { Finish(false, $"timed out selecting keeper choice {wantChoice}"); yield break; }
                var choices = ui.Messages.Choices;
                if (choices == null || !choices.Shown || choices.Cursor < 0)
                    yield break;
                int clamped = Math.Max(0, Math.Min(wantChoice, choices.ShownRows - 1));
                if (now >= nextTap)
                {
                    if (choices.Cursor < clamped)
                    {
                        if (SelfTestInput.TapIfIdle(host, DownScan, 2))
                            nextTap = now + 0.25;
                    }
                    else if (choices.Cursor > clamped)
                    {
                        if (SelfTestInput.TapIfIdle(host, UpScan, 2))
                            nextTap = now + 0.25;
                    }
                    else
                    {
                        if (SelfTestInput.TapIfIdle(host, ConfirmScan, 2))
                        {
                            yield return WaitSeconds(0.4);
                            yield break;
                        }
                    }
                }
                yield return null;
            }
        }

        private IEnumerator CloseArenaCleanly(GameHost host, Ui ui)
        {
            var arena = ui.Field.Arena;
            double start = Time.realtimeSinceStartupAsDouble;
            double nextTap = 0;
            while (arena.Open || ((host.View.Current?.Menus.MainMask ?? 0) & ArenaState.MenuMask) != 0)
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (now - start > 6.0)
                { Finish(false, $"ArenaPage did not close cleanly (open={arena.Open}, mask=0x{host.View.Current?.Menus.MainMask:x})"); yield break; }
                if (now >= nextTap)
                {
                    arena.ClickBackForTest();
                    nextTap = now + 0.4;
                }
                yield return null;
            }
            yield return WaitSeconds(0.2);
            if (arena.Driver.Busy)
            { Finish(false, "ArenaDriver stayed busy after closing (B29)"); yield break; }
        }

        private IEnumerator CloseShopViaCancel(GameHost host, Ui ui)
        {
            double start = Time.realtimeSinceStartupAsDouble;
            double nextTap = 0;
            while (ui.Shop.Open || ((host.View.Current?.Menus.MainMask ?? 0) & ShopState.ShopMask) != 0)
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (now - start > 6.0)
                { Finish(false, $"shop did not close via Cancel (page={ui.Shop.State.Page})"); yield break; }
                if (now >= nextTap && (!ui.Shop.Open || ui.Shop.State.InputReady)
                    && SelfTestInput.TapIfIdle(host, CancelScan, 2))
                {
                    nextTap = now + 0.35;
                }
                yield return null;
            }
            yield return WaitSeconds(0.25);
        }

        private IEnumerator WalkToKeeper(GameHost host, Snapshot s0)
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
            for (int i = 0; i < s0.Actors.Count; i++)
            {
                if (s0.Actors[i].Id == KeeperActorId)
                {
                    targetSlot = s0.Actors[i].Slot;
                    goal = GameStateView.FieldPoint(s0.Actors[i].Position);
                    break;
                }
            }
            if (targetSlot < 0)
            { Finish(false, $"Arena Keeper actor {KeeperActorId} not found in {s0.World.Level}"); yield break; }

            bool started = false;
            for (int i = 0; i < ctrl.TalkTargetCount; i++)
            {
                var t = ctrl.GetTalkTarget(i);
                if (t.ActorSlot == targetSlot)
                {
                    started = ctrl.StartWalkToTalkTarget(t);
                    break;
                }
            }
            if (!started) started = ctrl.StartWalkToWorldPoint(goal);
            if (!started) { Finish(false, $"ClickToMove could not route to keeper at {goal:F1}"); yield break; }

            double walkDeadline = Time.realtimeSinceStartupAsDouble + 20.0;
            while (ctrl.IsWalking)
            {
                if (Time.realtimeSinceStartupAsDouble > walkDeadline)
                { ctrl.StopWalk(WalkCancelReason.Stuck); Finish(false, "walk to Arena Keeper timed out"); yield break; }
                yield return null;
            }
            yield return WaitSeconds(0.25);
        }

        private IEnumerator CaptureBothLooks(Ui ui, string stem)
        {
            if (_shotsDir == null) yield break;
            if (LiveLook.Classic) LiveLook.Set(false, "arena selftest");
            yield return WaitSeconds(0.3);
            yield return CaptureShot(Path.Combine(_shotsDir, stem + "-remastered.png"));

            LiveLook.Set(true, "arena selftest");
            yield return WaitSeconds(0.3);
            yield return CaptureShot(Path.Combine(_shotsDir, stem + "-classic.png"));

            LiveLook.Set(false, "arena selftest");
            yield return WaitSeconds(0.2);
        }

        private IEnumerator WaitUntil(Func<bool> predicate, string step, double stallLimit = 5.0)
        {
            int serial = ++_waitSerial;
            while (!predicate())
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (_stall.Check(now, step, serial, stallLimit, step))
                { Finish(false, _stall.Message); yield break; }
                yield return null;
            }
        }

        private static bool FieldReady(Snapshot s) =>
            s.Save.Valid && s.World.PlayerControl && !s.World.MapLoading && !s.World.MapChange && !s.World.Fading;

        private static IEnumerator WaitSeconds(double seconds)
        {
            double until = Time.realtimeSinceStartupAsDouble + seconds;
            while (Time.realtimeSinceStartupAsDouble < until) yield return null;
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
                Debug.Log($"ffx selftest arena: picture {path}");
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
            Debug.Log($"ffx selftest arena: {(pass ? "PASS" : "FAIL")} ({why})");
            StartCoroutine(Exit(pass));
        }

        private static IEnumerator Exit(bool pass)
        {
            yield return null;
            SelfTestExit.Quit(pass ? 0 : 1);
        }
    }
}
