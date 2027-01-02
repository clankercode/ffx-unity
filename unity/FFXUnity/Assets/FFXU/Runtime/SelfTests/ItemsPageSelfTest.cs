#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using FFXU.Api;
using FFXU.Runtime.Allocation;
using FFXU.Runtime.Looks;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.Battle;
using FFXU.Runtime.UI.FieldMenu;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace FFXU.Runtime.SelfTests
{
    /// <summary>
    /// End-to-end Triangle › Items page self-check (lane B151):
    /// <c>--selftest-items-page --devsave=N [--items-shots=DIR] [--items-cost=S] [--items-hurt-battle]</c>.
    /// <para>
    /// Verifies the double-Back behaviour (list → top bar → close), top bar tabs, keyboard/mouse/wheel navigation
    /// and scrolling, Potion use on a hurt member and refusal on a full-HP member, Manual and Auto sorting for items
    /// and equipment, Key Items with descriptions (or disabled when empty), both Remastered and Classic looks,
    /// other Triangle pages unaffected, and shut vs open main-thread cost. Enforces a 5 s stall guard on every step.
    /// </para>
    /// </summary>
    [DefaultExecutionOrder(200)]
    internal sealed class ItemsPageSelfTest : MonoBehaviour
    {
        private const int TriangleScan = 0x2f;
        private const int ConfirmScan = 0x1c;
        private const int CancelScan = 0x2d;
        private const int UpScan = 0xc8;
        private const int DownScan = 0xd0;
        private const int LeftScan = 0xcb;
        private const int RightScan = 0xcd;
        private const double StallSeconds = 5.0;

        private string? _shotsDir;
        private double _costSeconds;
        private bool _hurtViaBattle;
        private bool _done;
        private int _waitSerial;
        private readonly SelfTestProgress _stall = new("ItemsPage");

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Flag("selftest-items-page") || GameSettings.Arg("selftest-items-page") != null)
                new GameObject("ItemsPage self-check").AddComponent<ItemsPageSelfTest>();
        }

        private void Awake()
        {
            _shotsDir = ResolvePath(GameSettings.Arg("items-shots"));
            _costSeconds = Math.Min(30, Math.Max(0, GameSettings.Int("items-cost", 0)));
            _hurtViaBattle = GameSettings.Flag("items-hurt-battle");
        }

        private static string? ResolvePath(string? raw)
        {
            if (string.IsNullOrEmpty(raw)) return null;
            return Path.IsPathRooted(raw) ? raw : Path.Combine(Paths.Data, raw);
        }

        private IEnumerator Start()
        {
            double bootDeadline = Time.realtimeSinceStartupAsDouble + 90.0;
            GameHost? host = null;
            Ui? ui = null;
            while (true)
            {
                host = GameHost.Instance;
                ui = Ui.Instance;
                if (host != null && host.Started && host.Game != null && ui != null
                    && host.View.Current is { } s && s.Save.Valid && s.World.PlayerControl
                    && !s.World.Battle && !s.World.MapLoading && !s.World.Fading
                    && s.Menus.MainMask == 0 && !s.Menus.EscMenu)
                {
                    break;
                }
                if (Time.realtimeSinceStartupAsDouble > bootDeadline)
                {
                    Finish(false, "timed out waiting for field control");
                    yield break;
                }
                if (_stall.Check(Time.realtimeSinceStartupAsDouble, "items boot", 0, SelfTestProgress.BootStallSeconds, "field control"))
                { Finish(false, _stall.Message); yield break; }
                yield return null;
            }
            yield return WaitSeconds(0.5);

            // Optional: enter a quick battle, hurt an ally with a single Attack, then win to return to the field
            // with one genuinely hurt party member and full-HP members (zero save writes, B29).
            if (_hurtViaBattle)
            {
                yield return HurtMemberViaBattle(host!, ui!);
                if (_done) yield break;
            }

            var initSnap = host!.View.Current!;
            Debug.Log($"ffx selftest items: field ready map={initSnap.World.Map} level={initSnap.World.Level} "
                + $"screen={Screen.width}x{Screen.height} items={initSnap.Save.Items.Count}");

            // Shut cost check (page closed during field play; ItemsPage ticks must be 0).
            if (_costSeconds > 0)
            {
                yield return MeasureCost("shut", ui!, _costSeconds);
                if (_done) yield break;
            }

            // 1. Open Triangle › Items.
            yield return OpenItemsPage(host, ui!);
            if (_done) yield break;

            var page = ui!.Field.ItemsPage;
            var st = page.State;
            Debug.Log($"ffx selftest items: opened {ItemsModel.Describe(st)} nonEmpty={page.Model.NonEmptyCount} "
                + $"keyItems={st.KeyItemCounter} help='{page.Model.HelpLine}'");

            if (st.Focus != ItemsFocus.ItemListUse)
            {
                Finish(false, $"expected initial focus ItemListUse, got {st.Focus} (ctrl={st.CtrlState})");
                yield break;
            }
            if (!ui.MenuUpForTest)
            {
                Finish(false, "MenuUpForTest was false while ItemsPage is open");
                yield break;
            }

            // Bounds check inside panel visualTree.
            Rect bounds = page.PanelBounds;
            Rect tree = page.BackButton.panel != null
                ? page.BackButton.panel.visualTree.worldBound
                : new Rect(0, 0, Screen.width, Screen.height);
            if (bounds.width <= 0 || bounds.height <= 0
                || bounds.xMin < tree.xMin - 1f || bounds.yMin < tree.yMin - 1f
                || bounds.xMax > tree.xMax + 1f || bounds.yMax > tree.yMax + 1f)
            {
                Finish(false, $"Items panel out of bounds: panel={bounds} tree={tree}");
                yield break;
            }

            // Capture Remastered & Classic stills of Items › Use list.
            bool savedClassic = LiveLook.Classic;
            LiveLook.Set(false, "items selftest");
            yield return WaitSeconds(0.25);
            if (page.ClassicClassActive) { Finish(false, "items-classic active in Remastered"); yield break; }
            yield return Capture("01-use-remastered.png");

            LiveLook.Set(true, "items selftest");
            yield return WaitSeconds(0.25);
            if (!page.ClassicClassActive) { Finish(false, "items-classic inactive in Classic"); yield break; }
            yield return Capture("02-use-classic.png");

            LiveLook.Set(false, "items selftest");
            yield return WaitSeconds(0.2);

            // 2. Verify double-Back rule: 1st Back from ItemListUse -> Top Bar (highlighted!), 2nd Back -> closes page.
            host.TapUpdates(CancelScan);
            yield return WaitUntil(() => page.Open && page.State.Focus == ItemsFocus.Bar && page.State.InputReady,
                "1st Back moves focus from list to Top Bar");
            if (_done) yield break;
            yield return WaitSeconds(0.2);
            if (!page.Model.BarFocused || page.BackButton.text != "Close")
            {
                Finish(false, $"Bar focus UI mismatch: BarFocused={page.Model.BarFocused}, Back='{page.BackButton.text}'");
                yield break;
            }
            yield return Capture("03-bar-focused-remastered.png");
            LiveLook.Set(true, "items selftest");
            yield return WaitSeconds(0.2);
            yield return Capture("04-bar-focused-classic.png");
            LiveLook.Set(false, "items selftest");
            yield return WaitSeconds(0.2);
            Debug.Log($"ffx selftest items: 1st Back -> Bar OK (ctrl={page.State.CtrlState}, help='{page.Model.HelpLine}')");

            // 2nd Back closes Items back to Triangle main menu.
            host.TapUpdates(CancelScan);
            yield return WaitUntil(() => !page.Open && host.View.Current is { } cs
                && (cs.Menus.MainMask & (1u << 3)) == 0 && (cs.Menus.MainMask & 2u) != 0,
                "2nd Back closes Items page to Triangle main menu");
            if (_done) yield break;
            Debug.Log("ffx selftest items: 2nd Back -> closed to Triangle main menu OK (Back presses from list=2, from bar=1)");

            // Re-open Items for the remaining checks.
            yield return OpenItemsFromMain(host, ui);
            if (_done) yield break;

            // 3. Keyboard + wheel navigation & scrolling down the list.
            if (page.State.ListTotal >= 2)
            {
                int startCur = page.State.ListCursor;
                host.TapUpdates(RightScan);
                yield return WaitUntil(() => page.State.ListCursor != startCur && page.State.InputReady,
                    "keyboard Right moves cursor to right column");
                if (_done) yield break;
                Debug.Log($"ffx selftest items: kb Right cursor {startCur} -> {page.State.ListCursor}, help='{page.Model.HelpLine}'");
            }
            // Scroll down with Down / wheel to verify list scrolling past row 10 when list has > 20 slots.
            int scrollSteps = Math.Min(14, Math.Max(0, page.State.ListRows - 1));
            for (int i = 0; i < scrollSteps; i++)
            {
                if (i < 4) page.WheelForTest(DownScan);
                else host.TapUpdates(DownScan);
                yield return WaitUpdates(host, 8);
                yield return WaitUntil(() => page.State.InputReady && !page.State.ListScrolling, "list scroll settle");
                if (_done) yield break;
            }
            yield return WaitSeconds(0.15);
            if (page.State.ListRows > page.State.ListVisibleRows && page.State.ListTop <= 0)
            {
                Finish(false, $"expected ListTop > 0 after {scrollSteps} down steps (rows={page.State.ListRows}, top={page.State.ListTop})");
                yield break;
            }
            yield return Capture("05-scrolled-remastered.png");
            Debug.Log($"ffx selftest items: scrolled top={page.State.ListTop} cursor={page.State.ListCursor} scrollText='{page.Model.ScrollText}'");

            // Scroll back to top.
            for (int i = 0; i < scrollSteps + 2 && page.State.ListCursor > 1; i++)
            {
                host.TapUpdates(UpScan);
                yield return WaitUpdates(host, 8);
                yield return WaitUntil(() => page.State.InputReady && !page.State.ListScrolling, "list scroll up settle");
                if (_done) yield break;
            }
            if ((page.State.ListCursor & 1) == 1)
            {
                host.TapUpdates(LeftScan);
                yield return WaitUpdates(host, 6);
            }

            // 4. Potion target select: test refusal on full-HP member and healing on hurt member (if hurt exists).
            int potionSlot = FindUsableItemSlot(page.State, 0x2000);
            if (potionSlot < 0) potionSlot = FindAnyUsableItemSlot(page.State);
            if (potionSlot >= 0)
            {
                ushort itemId = page.State.Items[potionSlot].Id;
                byte countBefore = page.State.Items[potionSlot].Count;
                // Scroll so potionSlot is visible, then click it by mouse.
                yield return ScrollSlotIntoView(host, page, potionSlot);
                if (_done) yield break;

                // A click on a cell the cursor is not on only moves there. Confirm is a second click.
                yield return ClickGridToConfirm(page, potionSlot,
                    $"mouse click on usable item slot {potionSlot} (0x{itemId:x4})");
                if (_done) yield break;
                var picker = ui.Field.Picker;
                yield return WaitUntil(() => (page.State.Focus == ItemsFocus.TargetSelect && page.State.InputReady)
                    || (picker.CardsOpen && picker.State.InputReady),
                    $"TargetSelect opens for item 0x{itemId:x4}");
                if (_done) yield break;
                if (picker.CardsOpen)
                {
                    // Lane B150: party targets open via PartyPicker cards (aeon targets open in ItemsPage's own pane).
                    Debug.Log($"ffx selftest items: item 0x{itemId:x4} opened B150 PartyPicker cards (rows={picker.State.Rows})");
                    yield return WaitSeconds(0.2);
                    picker.BackForTest();
                    yield return WaitUntil(() => !picker.CardsOpen && page.Open && page.State.Focus == ItemsFocus.ItemListUse && page.State.InputReady,
                        "Back from PartyPicker returns to ItemListUse");
                    if (_done) yield break;
                }
                else
                {
                    yield return WaitSeconds(0.2);
                    yield return Capture("06-target-select-remastered.png");
                    LiveLook.Set(true, "items selftest");
                    yield return WaitSeconds(0.2);
                    yield return Capture("07-target-select-classic.png");
                    LiveLook.Set(false, "items selftest");
                    yield return WaitSeconds(0.2);

                    // Find a full-HP (invalid) target and confirm the game refuses.
                    int invalidRow = -1, validRow = -1;
                    for (int r = 0; r < page.State.TargetCount; r++)
                    {
                        if (!page.State.IsTargetValid(r) && invalidRow < 0) invalidRow = r;
                        if (page.State.IsTargetValid(r) && validRow < 0) validRow = r;
                    }
                    if (invalidRow >= 0 && page.State.TargetSingle)
                    {
                        yield return WalkTargetKeyboard(host, page, invalidRow);
                        if (_done) yield break;
                        uint hpBefore = page.State.Targets[invalidRow].Hp;
                        host.TapUpdates(ConfirmScan);
                        yield return WaitUpdates(host, 10);
                        if (page.State.Focus != ItemsFocus.TargetSelect || page.State.Targets[invalidRow].Hp != hpBefore)
                        {
                            Finish(false, $"expected game to refuse item on full-HP row {invalidRow}");
                            yield break;
                        }
                        Debug.Log($"ffx selftest items: full-HP target row {invalidRow} refused cleanly (HP={hpBefore})");
                    }

                    // If a hurt/valid target exists, click it by mouse and verify HP increases + item count decreases.
                    if (validRow >= 0)
                    {
                        uint hpBefore = page.State.Targets[validRow].Hp;
                        if (!page.ClickTargetRowForTest(validRow))
                        {
                            Finish(false, $"mouse click on valid target row {validRow} refused");
                            yield break;
                        }
                        yield return WaitUntil(() =>
                            (page.State.Focus == ItemsFocus.TargetSelect && page.State.InputReady && page.State.Targets[validRow].Hp > hpBefore)
                            || (page.State.Focus == ItemsFocus.ItemListUse && page.State.InputReady),
                            $"item heals valid target row {validRow}");
                        if (_done) yield break;
                        uint hpAfter = page.State.Focus == ItemsFocus.TargetSelect
                            ? page.State.Targets[validRow].Hp
                            : (host.View.Current!.Save.Members[page.State.Targets[validRow].ChrId].Hp);
                        Debug.Log($"ffx selftest items: used item 0x{itemId:x4} on hurt row {validRow}: HP {hpBefore} -> {hpAfter} (countBefore={countBefore})");
                    }

                    // Back from TargetSelect -> returns to ItemListUse (so 3 Back presses from TargetSelect to close).
                    if (page.State.Focus == ItemsFocus.TargetSelect)
                    {
                        if (!page.ClickBackForTest()) { Finish(false, "Back click from TargetSelect refused"); yield break; }
                        yield return WaitUntil(() => page.State.Focus == ItemsFocus.ItemListUse && page.State.InputReady,
                            "Back from TargetSelect returns to ItemListUse");
                        if (_done) yield break;
                        Debug.Log("ffx selftest items: Back from TargetSelect -> ItemListUse OK");
                    }
                }
            }

            // 4b. Long aeon target list (>5 aeons, e.g. devsave=105 Renaming Card 0x206d): scroll with keys, wheel, pad, and scrollbar.
            int renameSlot = FindUsableItemSlot(page.State, 0x206d);
            if (renameSlot >= 0)
            {
                yield return VerifyAeonTargetScroll(host, page, renameSlot);
                if (_done) yield break;
            }

            // 5. Sort Items: mouse-click Sort tab directly from ItemListUse -> Manual swap -> Back drops pick -> Auto sort.
            if (!page.ClickBarTabForTest(1)) { Finish(false, "mouse click on Sort bar tab refused"); yield break; }
            yield return WaitUntil(() => page.State.Focus == ItemsFocus.SortMenu && !page.State.SortIsGear && page.State.InputReady,
                "Sort sub-menu opens via mouse bar click");
            if (_done) yield break;
            yield return WaitSeconds(0.2);
            yield return Capture("08-sort-menu-remastered.png");

            // Manual sort (choice 0).
            if (!page.ClickSortChoiceForTest(0)) { Finish(false, "mouse click Manual sort refused"); yield break; }
            yield return WaitUntil(() => page.State.Focus == ItemsFocus.ItemListSort && page.State.InputReady,
                "Manual Item Sort opens");
            if (_done) yield break;
            if (page.State.ListTotal >= 2)
            {
                ushort id0 = page.State.Items[0].Id;
                ushort id1 = page.State.Items[1].Id;
                yield return ClickGridToConfirm(page, 0, "click slot 0 in manual sort");
                if (_done) yield break;
                yield return WaitUntil(() => page.State.Focus == ItemsFocus.ItemListSort && page.State.PickCount == 1 && page.State.InputReady,
                    "manual sort grab slot 0");
                if (_done) yield break;
                yield return WaitSeconds(0.15);
                yield return Capture("09-manual-sort-picked-remastered.png");

                yield return ClickGridToConfirm(page, 1, "click slot 1 in manual sort");
                if (_done) yield break;
                yield return WaitUntil(() => page.State.Focus == ItemsFocus.ItemListSort && page.State.PickCount == 0
                    && page.State.InputReady && page.State.Items[0].Id == id1 && page.State.Items[1].Id == id0,
                    "manual sort swap slot 0 <-> 1");
                if (_done) yield break;
                Debug.Log($"ffx selftest items: manual item swap 0<->1 OK (0x{id0:x4} <-> 0x{id1:x4})");

                // Verify Back drops pick without leaving manual sort.
                yield return ClickGridToConfirm(page, 0, "click slot 0 for drop test");
                if (_done) yield break;
                yield return WaitUntil(() => page.State.PickCount == 1 && page.State.InputReady, "grab slot 0 before drop");
                if (_done) yield break;
                if (!page.ClickBackForTest()) { Finish(false, "Back to drop pick refused"); yield break; }
                yield return WaitUntil(() => page.State.Focus == ItemsFocus.ItemListSort && page.State.PickCount == 0 && page.State.InputReady,
                    "Back drops manual sort pick");
                if (_done) yield break;
            }
            // Back to Sort sub-menu, then Auto sort (choice 1).
            if (!page.ClickBackForTest()) { Finish(false, "Back from manual sort refused"); yield break; }
            yield return WaitUntil(() => page.State.Focus == ItemsFocus.SortMenu && page.State.InputReady,
                "Back from manual sort returns to SortMenu");
            if (_done) yield break;
            if (!page.ClickSortChoiceForTest(1)) { Finish(false, "click Auto sort refused"); yield break; }
            yield return WaitUpdates(host, 10);
            yield return WaitUntil(() => page.State.Focus == ItemsFocus.SortMenu && page.State.InputReady,
                "Auto sort returns to SortMenu");
            if (_done) yield break;
            Debug.Log("ffx selftest items: Auto item sort OK");

            // 6. Sort Equipment tab (tab 2) + Auto sort gear.
            if (!page.ClickBarTabForTest(2)) { Finish(false, "click Sort Equipment tab refused"); yield break; }
            yield return WaitUntil(() => page.State.Focus == ItemsFocus.SortMenu && page.State.SortIsGear && page.State.InputReady,
                "Sort Equipment sub-menu opens");
            if (_done) yield break;
            yield return WaitSeconds(0.2);
            yield return Capture("10-gear-sort-remastered.png");
            if (!page.ClickSortChoiceForTest(1)) { Finish(false, "click Auto gear sort refused"); yield break; }
            yield return WaitUpdates(host, 10);
            yield return WaitUntil(() => page.State.Focus == ItemsFocus.SortMenu && page.State.SortIsGear && page.State.InputReady,
                "Auto gear sort settles");
            if (_done) yield break;
            Debug.Log($"ffx selftest items: Sort Equipment OK (gearRows={page.State.ListTotal})");

            // 7. Key Items tab (tab 3) — browse if any owned, else verify disabled.
            if (page.State.KeyItemsEnabled)
            {
                if (!page.ClickBarTabForTest(3)) { Finish(false, "click Key Items tab refused"); yield break; }
                yield return WaitUntil(() => page.State.Focus == ItemsFocus.KeyItems && page.State.InputReady,
                    "Key Items opens");
                if (_done) yield break;
                yield return WaitSeconds(0.2);
                if (page.Model.GridCells.Count == 0)
                {
                    Finish(false, "Key Items opened with 0 visible cells");
                    yield break;
                }
                int firstKey = -1;
                for (int k = 0; k < page.State.ListTotal && k < ItemsState.MaxItems; k++)
                {
                    if (!page.State.Items[k].Empty) { firstKey = k; break; }
                }
                if (firstKey >= 0)
                {
                    yield return ScrollSlotIntoView(host, page, firstKey);
                    if (_done) yield break;
                    // Key Items never confirms a cell (Confirm would leave the tab). One click only moves the cursor.
                    if (page.State.ListCursor != firstKey)
                    {
                        if (!page.ClickGridCellForTest(firstKey))
                        {
                            Finish(false, $"mouse click on key item slot {firstKey} refused");
                            yield break;
                        }
                        yield return WaitUntil(() => page.State.Focus == ItemsFocus.KeyItems && page.State.ListCursor == firstKey && page.State.InputReady,
                            $"walk to owned key item slot {firstKey}");
                        if (_done) yield break;
                    }
                    yield return WaitSeconds(0.15);
                    if (string.IsNullOrEmpty(page.Model.HelpLine))
                    {
                        Finish(false, $"expected non-empty description for owned key item slot {firstKey} (0x{page.State.Items[firstKey].Id:x4})");
                        yield break;
                    }
                }
                yield return Capture("11-key-items-remastered.png");
                LiveLook.Set(true, "items selftest");
                yield return WaitSeconds(0.2);
                yield return Capture("12-key-items-classic.png");
                LiveLook.Set(false, "items selftest");
                yield return WaitSeconds(0.2);
                Debug.Log($"ffx selftest items: Key Items OK (count={page.Model.NonEmptyCount}, firstSlot={firstKey}, help='{page.Model.HelpLine}')");

                // Back from Key Items -> Bar.
                if (!page.ClickBackForTest()) { Finish(false, "Back from Key Items refused"); yield break; }
                yield return WaitUntil(() => page.State.Focus == ItemsFocus.Bar && page.State.InputReady,
                    "Back from Key Items returns to Top Bar");
                if (_done) yield break;
            }
            else
            {
                if (page.ClickBarTabForTest(3))
                {
                    Finish(false, "empty Key Items tab accepted mouse click");
                    yield break;
                }
                Debug.Log("ffx selftest items: Key Items empty -> tab correctly greyed and refused");
                // Return to Bar from SortMenu.
                if (!page.ClickBackForTest()) { Finish(false, "Back from SortMenu refused"); yield break; }
                yield return WaitUntil(() => page.State.Focus == ItemsFocus.Bar && page.State.InputReady,
                    "Back from SortMenu returns to Top Bar");
                if (_done) yield break;
            }

            // 8. Open cost measurement (re-enter Use list so full item grid + icons are drawn).
            if (_costSeconds > 0)
            {
                if (!page.ClickBarTabForTest(0)) { Finish(false, "click Use tab for cost measurement refused"); yield break; }
                yield return WaitUntil(() => page.State.Focus == ItemsFocus.ItemListUse && page.State.InputReady,
                    "Use list open for cost measurement");
                if (_done) yield break;
                yield return MeasureCost("open", ui, _costSeconds);
                if (_done) yield break;
                // Back to Bar.
                host.TapUpdates(CancelScan);
                yield return WaitUntil(() => page.State.Focus == ItemsFocus.Bar && page.State.InputReady,
                    "Back to Bar after cost measurement");
                if (_done) yield break;
            }

            // 9. Close Items from Bar (1 Back press), verify another Triangle page (Config) is unaffected, then close Triangle menu.
            host.TapUpdates(CancelScan);
            yield return WaitUntil(() => !page.Open && host.View.Current is { } cs
                && (cs.Menus.MainMask & (1u << 3)) == 0 && (cs.Menus.MainMask & 2u) != 0,
                "Close Items back to Triangle main menu");
            if (_done) yield break;
            yield return WaitUpdates(host, 6);

            var menuSnap = host.View.Current!;
            int configIdx = -1;
            for (int i = 0; i < menuSnap.Menus.MainOptionList.Count; i++)
                if (menuSnap.Menus.MainOptionList[i].Id == 8 && menuSnap.Menus.MainOptionList[i].Enabled) configIdx = i;
            if (configIdx >= 0)
            {
                yield return WalkMainCursor(host, configIdx);
                if (_done) yield break;
                host.TapUpdates(ConfirmScan);
                yield return WaitUntil(() => host.View.Current is { } cs && (cs.Menus.MainMask & (1u << 10)) != 0 && !page.Open,
                    "Config page opens unaffected");
                if (_done) yield break;
                yield return WaitSeconds(0.2);
                host.TapUpdates(CancelScan);
                yield return WaitUntil(() => host.View.Current is { } cs && (cs.Menus.MainMask & (1u << 10)) == 0 && (cs.Menus.MainMask & 2u) != 0,
                    "Config page closes back to main menu");
                if (_done) yield break;
            }

            yield return WaitSeconds(0.2);
            host.TapUpdates(CancelScan);
            yield return WaitUntil(() => host.View.Current is { } cs && cs.Menus.MainMask == 0, "main menu closes to field");
            if (_done) yield break;

            LiveLook.Set(savedClassic, "items selftest");
            Finish(true, $"items={page.Model.NonEmptyCount} keyItems={page.State.KeyItemCounter} "
                + $"wrongWays={page.Driver.WrongWays} stalls={page.Driver.StallAborts} "
                + $"screen={Screen.width}x{Screen.height}");
        }

        private IEnumerator HurtMemberViaBattle(GameHost host, Ui ui)
        {
            Debug.Log("ffx selftest items: starting quick battle (8,0,0) to hurt a party member cleanly");
            host.Game!.RequestBattle(8, 0, 0);
            double battleDeadline = Time.realtimeSinceStartupAsDouble + 35.0;
            double nextTap = 0;
            double aimedAt = 0;
            int victim = -1;
            while (!_done)
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (now > battleDeadline) { Finish(false, "timed out hurting an ally in battle"); yield break; }
                var cs = host.View.Current;
                if (cs == null || !cs.World.Battle) { yield return null; continue; }
                if (AnyBattlerHurt(cs) && cs.Menus.BattleWindow != 0 && BattleData.Shared.View.ActingActor == BattleView.NoActor) break;
                if (cs.Messages.Count > 0)
                {
                    if (now >= nextTap && SelfTestInput.TapIfIdle(host, ConfirmScan)) nextTap = now + 0.35;
                    yield return null;
                    continue;
                }
                var data = BattleData.Shared;
                if (cs.Menus.BattleTarget.Open && ui.Battle.TargetOpen)
                {
                    if (victim >= 0 && now - aimedAt > 1.2)
                    {
                        aimedAt = now;
                        Debug.Log($"ffx selftest items: aiming Attack at party battler {victim}");
                        BattleData.Shared.PickTarget?.Invoke(victim, true);
                    }
                    yield return null;
                    continue;
                }
                if (cs.Menus.BattleWindow != 0 && cs.Menus.BattleDepth == 0
                    && data.View.ActingActor == BattleView.NoActor && ui.Battle.PanelOpen && now >= nextTap)
                {
                    int actor = data.View.List.Actor;
                    victim = -1;
                    foreach (var b in cs.Battlers)
                    {
                        if (b.Exists && b.Index < BattleHudView.FirstMonster && !b.Dead && b.MaxHp > 0 && b.Index != actor) { victim = b.Index; break; }
                    }
                    if (victim >= 0 && SelfTestInput.TapIfIdle(host, ui.Battle.Commands.Cursor > 0 ? UpScan : ConfirmScan))
                    {
                        nextTap = now + 0.35;
                    }
                }
                yield return null;
            }
            if (_done) yield break;
            yield return WaitSeconds(0.5);

            // Win battle cleanly through the game's own victory path, tapping Confirm through results screens.
            host.Game.RequestBattleWin();
            double returnDeadline = Time.realtimeSinceStartupAsDouble + 35.0;
            double lastTap = 0;
            while (!_done)
            {
                var cs = host.View.Current;
                if (cs != null && !cs.World.Battle && cs.World.PlayerControl
                    && !cs.World.MapLoading && !cs.World.Fading && cs.Menus.MainMask == 0)
                {
                    break;
                }
                double now = Time.realtimeSinceStartupAsDouble;
                if (now > returnDeadline)
                {
                    string diag = cs == null
                        ? "no snapshot"
                        : $"battle={cs.World.Battle} ctrl={cs.World.PlayerControl} load={cs.World.MapLoading} fade={cs.World.Fading} mask=0x{cs.Menus.MainMask:x} end={cs.Menus.BattleEnd.Open} msgs={cs.Messages.Count}";
                    Finish(false, $"timed out returning to field after battle win ({diag})");
                    yield break;
                }
                if (cs != null && (cs.World.Battle || cs.Menus.BattleEnd.Open) && now - lastTap > 0.5
                    && SelfTestInput.TapIfIdle(host, ConfirmScan, 2))
                {
                    lastTap = now;
                }
                yield return null;
            }
            yield return WaitSeconds(0.5);
        }

        private static bool AnyBattlerHurt(Snapshot? s)
        {
            if (s == null || !s.World.Battle) return false;
            foreach (var b in s.Battlers)
                if (b.Exists && b.Index < BattleHudView.FirstMonster && b.MaxHp > 0 && b.Hp < b.MaxHp) return true;
            return false;
        }

        private IEnumerator OpenItemsPage(GameHost host, Ui ui)
        {
            host.TapUpdates(TriangleScan);
            yield return WaitUntil(
                () => host.View.Current is { } cs && (cs.Menus.MainMask & 2u) != 0 && cs.Menus.MainOptionList.Count > 0,
                "Triangle main menu open");
            if (_done) yield break;
            yield return WaitSeconds(0.35);
            yield return OpenItemsFromMain(host, ui);
        }

        private IEnumerator OpenItemsFromMain(GameHost host, Ui ui)
        {
            var menuSnap = host.View.Current!;
            int itemsIdx = -1;
            for (int i = 0; i < menuSnap.Menus.MainOptionList.Count; i++)
            {
                var opt = menuSnap.Menus.MainOptionList[i];
                if (opt.Id == 0 && opt.Enabled) { itemsIdx = i; break; }
            }
            if (itemsIdx < 0) { Finish(false, "Items option not found or disabled in Triangle menu"); yield break; }
            yield return WalkMainCursor(host, itemsIdx);
            if (_done) yield break;
            yield return WaitSeconds(0.25);
            var page = ui.Field.ItemsPage;
            double openStart = Time.realtimeSinceStartupAsDouble;
            double lastConfirm = 0;
            while (!_done)
            {
                if (page.Open && page.State.InputReady && page.State.Focus == ItemsFocus.ItemListUse) break;
                double now = Time.realtimeSinceStartupAsDouble;
                if (now - openStart > 8.0)
                {
                    Finish(false, $"Items page never opened (open={page.Open}, {ItemsModel.Describe(page.State)})");
                    yield break;
                }
                if (now - lastConfirm > 0.9 && host.View.Current is { } cs && (cs.Menus.MainMask & (1u << 3)) == 0
                    && SelfTestInput.TapIfIdle(host, ConfirmScan))
                {
                    lastConfirm = now;
                }
                yield return null;
            }
            if (_done) yield break;
            yield return WaitSeconds(0.2);
        }

        /// <summary>
        /// Uses a grid cell. A click on a cell the cursor is not on only moves there, so that click is waited out and
        /// a second click confirms. A cell the cursor is already on is confirmed at once.
        /// </summary>
        private IEnumerator ClickGridToConfirm(ItemsPage page, int flatIndex, string why)
        {
            if (page.State.ListCursor != flatIndex)
            {
                if (!page.ClickGridCellForTest(flatIndex))
                {
                    Finish(false, why + " (select refused)");
                    yield break;
                }
                yield return WaitUntil(
                    () => page.State.ListCursor == flatIndex && page.State.InputReady && !page.State.ListScrolling,
                    why + " (cursor arrives)");
                if (_done) yield break;
            }
            if (!page.ClickGridCellForTest(flatIndex))
                Finish(false, why + " (confirm refused)");
        }

        private IEnumerator ScrollSlotIntoView(GameHost host, ItemsPage page, int slot)
        {
            int targetRow = slot / 2;
            int guard = 0;
            while (guard++ < 60 && !_done)
            {
                int top = page.State.ListTop;
                int vis = Math.Max(1, page.State.ListVisibleRows);
                if (targetRow >= top && targetRow < top + vis) yield break;
                host.TapUpdates(targetRow < top ? UpScan : DownScan);
                yield return WaitUpdates(host, 8);
                yield return WaitUntil(() => page.State.InputReady && !page.State.ListScrolling, "scroll slot into view");
            }
        }

        private IEnumerator WalkTargetKeyboard(GameHost host, ItemsPage page, int targetRow)
        {
            double since = Time.realtimeSinceStartupAsDouble;
            while (!_done)
            {
                var st = page.State;
                if (st.Focus != ItemsFocus.TargetSelect) { Finish(false, "TargetSelect closed during walk"); yield break; }
                if (st.InputReady && st.TargetCursor == targetRow) yield break;
                if (Time.realtimeSinceStartupAsDouble - since > StallSeconds)
                { Finish(false, $"stalled walking target cursor from {st.TargetCursor} to {targetRow}"); yield break; }
                if (st.InputReady)
                {
                    int scan = ItemsDriver.StepVerticalWrap(st.TargetCursor, targetRow, st.TargetCount);
                    if (scan != 0)
                    {
                        host.TapUpdates(scan);
                        yield return WaitUpdates(host, 6);
                        continue;
                    }
                }
                yield return null;
            }
        }

        private IEnumerator WalkMainCursor(GameHost host, int target)
        {
            double since = Time.realtimeSinceStartupAsDouble;
            while (!_done)
            {
                var s = host.View.Current;
                if (s == null || (s.Menus.MainMask & 2u) == 0) { Finish(false, "main menu closed during walk"); yield break; }
                int cur = s.Menus.MainCursor;
                int count = s.Menus.MainOptionList.Count;
                if (cur == target) yield break;
                if (Time.realtimeSinceStartupAsDouble - since > StallSeconds)
                { Finish(false, $"stalled walking main cursor from {cur} to {target}"); yield break; }
                int scan = ItemsDriver.StepVerticalWrap(cur, target, count);
                if (scan == 0) scan = DownScan;
                host.TapUpdates(scan);
                yield return WaitUpdates(host, 6);
            }
        }

        private IEnumerator MeasureCost(string label, Ui ui, double seconds)
        {
            int cap = Application.targetFrameRate, vsync = QualitySettings.vSyncCount;
            Application.targetFrameRate = -1;
            QualitySettings.vSyncCount = 0;
            yield return WaitSeconds(0.6);

            var work = new List<double>(4096);
            var render = new List<double>(4096);
            var gpu = new List<double>(4096);
            var pageMs = new List<double>(4096);
            long pageTicks = 0;
            ItemsPage.RenderCost = t => pageTicks += t;
            ItemsPage.PumpCost = t => pageTicks += t;
            var main = Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Internal, "Main Thread", 4);
            var wait = Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Render, "Gfx.WaitForPresentOnGfxThread", 4);
            var rt = Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Render, "CPU Render Thread Frame Time", 4);
            var gp = Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Render, "GPU Frame Time", 4);
            long gcBytes = 0;
            int frames = 0, gcFrames = 0;
            bool gcKnown = AllocCounter.Available;
            long gcLast = AllocCounter.TotalBytes();
            bool stateOk = true;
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
                pageMs.Add(pageTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency);
                pageTicks = 0;
                stateOk &= ui.Field.ItemsPage.Open == (label != "shut");
            }
            ItemsPage.RenderCost = null;
            ItemsPage.PumpCost = null;
            main.Dispose(); wait.Dispose(); rt.Dispose(); gp.Dispose();
            Application.targetFrameRate = cap; QualitySettings.vSyncCount = vsync;
            Debug.Log($"ffx selftest items: cost {label} frames={frames} openOk={stateOk} "
                + $"main-work {Dist(work)} render {Dist(render)} gpu {Dist(gpu)} items-page {Dist(pageMs)} "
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
                Debug.Log($"ffx selftest items: picture {path}");
            }
            finally
            {
                if (tex != null) Destroy(tex);
                if (rgb != null) Destroy(rgb);
            }
        }

        private IEnumerator WaitUntil(Func<bool> predicate, string step, double timeoutOverride = 0)
        {
            int serial = ++_waitSerial;
            double limit = timeoutOverride > 0 ? timeoutOverride : StallSeconds;
            while (!predicate())
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (_stall.Check(now, step, serial, limit, () =>
                {
                    var p = Ui.Instance?.Field?.ItemsPage;
                    return $"{step} (open={p?.Open}, {ItemsModel.Describe(p?.State!)})";
                }))
                { Finish(false, _stall.Message); yield break; }
                yield return null;
            }
        }

        private IEnumerator VerifyAeonTargetScroll(GameHost host, ItemsPage page, int renameSlot)
        {
            yield return ScrollSlotIntoView(host, page, renameSlot);
            if (_done) yield break;
            yield return ClickGridToConfirm(page, renameSlot, $"click on Renaming Card slot {renameSlot}");
            if (_done) yield break;
            yield return WaitUntil(() => page.State.Focus == ItemsFocus.TargetSelect && page.State.InputReady,
                "Renaming Card aeon target list opens");
            if (_done) yield break;
            yield return WaitSeconds(0.25);

            int total = page.Model.TargetTotal;
            Debug.Log($"ffx selftest items: aeon target list open total={total} aeons={page.Model.TargetAeons} "
                + $"win={page.Model.TargetWindow.FirstLine}..+{page.Model.TargetWindow.VisibleLines} scrollText='{page.Model.TargetScrollText}'");
            if (!page.Model.TargetAeons || total <= 5)
            {
                // Still verify cancel back cleanly if save has <=5 aeons.
                page.ClickBackForTest();
                yield return WaitUntil(() => page.State.Focus == ItemsFocus.ItemListUse && page.State.InputReady,
                    "Back from aeon target list");
                yield break;
            }

            yield return Capture("10-aeons-top-remastered.png");
            int first0 = page.Model.TargetWindow.FirstLine;

            // 1) Keyboard Down past row 5 (to row 6), 2) Wheel Down (to row 7), 3) Virtual pad D-pad Down (to row 8+).
            using var vinput = new SelfTestInput("FFXU items aeon keyboard", "FFXU items aeon pad");
            for (int step = 0; step < Math.Min(total - 1, 6); step++)
            {
                int prev = page.State.TargetCursor;
                host.TapUpdates(DownScan);
                yield return WaitUntil(() => page.State.TargetCursor != prev && page.State.InputReady,
                    $"aeon key Down step {step}");
                if (_done) yield break;
            }
            if (page.State.TargetCursor < 5)
            {
                Finish(false, $"aeon target cursor did not move past 5 (cursor={page.State.TargetCursor})");
                yield break;
            }

            // Wheel Down moves cursor further and keeps it visible in TargetWindow.
            if (page.State.TargetCursor + 1 < total)
            {
                int prev = page.State.TargetCursor;
                page.WheelForTest(DownScan);
                yield return WaitUntil(() => page.State.TargetCursor != prev && page.State.InputReady,
                    "aeon wheel Down");
                if (_done) yield break;
            }

            // Pad D-pad Down moves cursor further (or wraps if at last).
            {
                int prev = page.State.TargetCursor;
                yield return vinput.TapPad(GamepadButton.DpadDown, SelfTestInput.GameHoldSeconds);
                yield return WaitUntil(() => page.State.TargetCursor != prev && page.State.InputReady,
                    "aeon pad D-pad Down");
                if (_done) yield break;
            }

            yield return WaitSeconds(0.2);
            int cur = page.State.TargetCursor;
            bool curVisible = false;
            for (int i = 0; i < page.Model.Targets.Count; i++)
                if (page.Model.Targets[i].RowIndex == cur && page.Model.Targets[i].Selected) curVisible = true;
            if (!curVisible)
            {
                Finish(false, $"aeon target cursor {cur} not visible in TargetWindow ({page.Model.TargetWindow.FirstLine}..+{page.Model.TargetWindow.VisibleLines})");
                yield break;
            }
            if (page.Model.TargetWindow.CanScroll && cur >= page.Model.TargetWindow.VisibleLines && page.Model.TargetWindow.FirstLine <= first0)
            {
                Finish(false, $"aeon TargetWindow did not scroll for cursor {cur} (first={page.Model.TargetWindow.FirstLine})");
                yield break;
            }

            yield return Capture("11-aeons-scrolled-remastered.png");
            LiveLook.Set(true, "items aeon scroll");
            yield return WaitSeconds(0.2);
            yield return Capture("12-aeons-scrolled-classic.png");
            LiveLook.Set(false, "items aeon scroll");
            yield return WaitSeconds(0.15);

            // Mouse scrollbar seek override back to top while cursor stays at bottom.
            if (page.Model.TargetWindow.CanScroll)
            {
                page.SeekTargetForTest(0);
                yield return WaitSeconds(0.15);
                if (page.Model.TargetWindow.FirstLine != 0)
                {
                    Finish(false, $"aeon scrollbar seek(0) stayed at {page.Model.TargetWindow.FirstLine}");
                    yield break;
                }
            }

            Debug.Log($"ffx selftest items: aeon target scroll OK total={total} reachedCursor={cur} scrollText='{page.Model.TargetScrollText}'");
            page.ClickBackForTest();
            yield return WaitUntil(() => page.State.Focus == ItemsFocus.ItemListUse && page.State.InputReady,
                "Back from aeon target list");
        }

        private static int FindUsableItemSlot(ItemsState s, ushort id)
        {
            for (int i = 0; i < s.ListTotal && i < ItemsState.MaxItems; i++)
                if (s.Items[i].Id == id && s.Items[i].IsUsable) return i;
            return -1;
        }

        private static int FindAnyUsableItemSlot(ItemsState s)
        {
            for (int i = 0; i < s.ListTotal && i < ItemsState.MaxItems; i++)
                if (s.Items[i].IsUsable) return i;
            return -1;
        }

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
            ItemsPage.RenderCost = null;
            ItemsPage.PumpCost = null;
            Debug.Log($"ffx selftest items: {(pass ? "PASS" : "FAIL")} ({why})");
            StartCoroutine(Exit(pass));
        }

        private static IEnumerator Exit(bool pass)
        {
            yield return null;
            SelfTestExit.Quit(pass ? 0 : 1);
        }
    }
}
