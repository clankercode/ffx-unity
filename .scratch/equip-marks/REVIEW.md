land with follow-ups
reviewed head e965063e5

## Summary

Independent review of lane **B391 (`equip-marks`)** starting from implementer head `ee8aa0d84` (report at `c729a77fb`). Merged `ffxu-dev` (`f22e21adb`), resolved the Lua Mod API 21 collision by renumbering `ffxu.equip_marks` to **API 22**, rebuilt the native plugin, fixed 5 groups of bugs discovered during audit (each in its own commit with failing-first EditMode tests), and verified with EditMode tests, a clean Linux player build, live self-tests at ×1 (`1600×900`, 200% UI scale) and ×4 (`1280×960`, 100% UI scale), visual inspection of both the lane's and review's screenshots, and `sweep 7 15 27`.

---

## Merge & Lua API Renumbering

- **`df467f99b`** — `lane(equip-marks): merge ffxu-dev and renumber equip_marks to API 22`
  - Merged `ffxu-dev` (`f22e21adb`), where B384 (`blitz-top-scorers`) had already claimed `ModHost.Api21.cs` and `ModManifest.CurrentApi = 21`.
  - Kept B384's `ModHost.Api21.cs` and `.meta` intact, moved B391's `ffxu.equip_marks` binding to `ModHost.Api22.cs` (with its own GUID in `ModHost.Api22.cs.meta`), bumped `ModManifest.CurrentApi` to `22`, moved the `ffxu.equip_marks` documentation under `## API version 22` in `docs/modding.md` (immediately after `## API version 21` and before `## Live reload`), updated `ModdingTests.cs`, and renamed `ModdingApi21Tests.cs` to `ModdingApi22Tests.cs`.
  - Rebuilt and installed `libffx_unity_core.so` (`tools/native.sh build linux && tools/native.sh install-unity linux`) after the merge and verified exports (`ffxu_blitz_scorers`, `ffxu_equipment_state`, `ffxu_shop_state`).

---

## Findings & Fixes

### 1. Shop Sell-All, Duplicate Marks, Max-Gil Detection, and Interrupts
- **Commit**: `c18cf490a` — `lane(equip-marks): harden shop sell-all, duplicate marks, and interrupts`
- **Findings**:
  1. **Duplicate Favourite oversell**: Confirming sale of 1 Favourite piece started a `SellBatch` without a sold-count cap; if an identical duplicate existed, `PickNextSellTarget` matched it by fingerprint and sold a second piece without confirmation.
  2. **Wrong-row confirm risk**: `ShopDriver` did not validate the target game index / row on both `SellList` and `SellConfirm`, risking confirming a different row if FFX cursor/state shifted mid-walk.
  3. **Duplicate mark deletion**: `EquipmentMarksStore.RemoveExact` fell back to removing the first matching fingerprint when the exact slot was unmarked, so selling an unmarked duplicate deleted a Favourite mark on another slot.
  4. **Max-Gil (`999,999,999`) sale detection**: FFX's weapon shop leaves an empty `—` row instead of shrinking `Sell.Count`, so when gil could not increase, `ShopView` missed sale completion and failed to clear the sold mark (later transferring it onto a duplicate during `Reconcile`).
  5. **Double-press / interrupt leaks**: Stray Confirm presses during `SellingBatch` or right after closing our modal could reach FFX; window focus loss mid-batch did not abort the batch; `OnDialogClick`, `OnTabClick`, and `OnListWheel` were not gated during modals/batches; `OnListWheel` stepped raw game indices instead of `DisplayToGame`; `Ui.cs` did not block `Shop.Pump` while `RoomMap.MapView.Active` or `StateOverlay.FullOpen`; `ReadOwnModalInput` bypassed `GameInput.ConfirmPressedThisFrame()` / `ReadHeldDirection()`.
- **Fixes**:
  - `ShopDriver.cs`: capped batch sales at `_batchTotalPlanned`, added `_batchTargetGameIdx` + `_batchValidator` checked on both `SellList` and `SellConfirm`, and tracked `DialogCursor` progress.
  - `EquipmentMarksStore.cs`: removed fingerprint-only fallback from `RemoveExact`.
  - `ShopView.cs`: extracted `ObserveWeaponShopMarks` (called in both `RenderCore` and `RenderStagedForTest`), detected sales via `EquipUsed` drop and `!HasExactGearAtSlot` in addition to `Gil`/`Sell.Count`, snapshotted confirmed `(Slot, Fingerprint)` batch targets at modal open, matched exact `(Slot, Fingerprint)` in `FindExactGearEntry`, withheld Confirm during `SellingBatch` + 0.25s post-modal grace, stopped batch on focus loss (`_hadFocusDuringBatch && !host.Focused`), gated click/wheel handlers and made `OnListWheel` follow `DisplayToGame`, and routed modal input through `GameInput`.
  - `Ui.cs`: added `RoomMap.MapView.Active || StateOverlay.FullOpen` to `Shop.Pump` `blocked`.
- **Failing-first tests** (`EquipmentMarksTests.cs`):
  - `SellFavouriteWithIdenticalDuplicateSellsOnlyOneConfirmedPiece`
  - `RemoveExactDoesNotDeleteMarkedDuplicateWhenUnmarkedDuplicateIsSold`
  - `SellAllAtMaxGilRemovesSoldMarkWithoutTransferringToDuplicate`
  - `SellBatchStopsCleanlyOnInterruptsAndNeverConfirmsWrongRow`

### 2. Reordered Battle & Shop Walks (Scroll Abort, Long-List Timeout, Highlight Jump)
- **Commit**: `3f7748618` — `lane(equip-marks): keep reordered battle and shop walks anchored without scroll abort`
- **Findings**:
  1. **Battle gear walk aborted at row 7**: `BattleMenuView` included `_top * 4096` in `scope`, so walking down to a Favourite pinned near the top whose real game slot lay past `MaxRows = 6` scrolled `_top` and triggered `MenuList`'s scope-change clear mid-walk.
  2. **Long battle gear lists timed out**: `MenuList` used a fixed 4s timeout from walk start rather than stall progress, aborting long walks (25+ rows) before reaching the target.
  3. **Shop reordered highlight jump**: During a multi-step reordered walk in `ShopModel.Build`, the visible highlight jumped through intermediate game rows instead of staying anchored on the pending target.
- **Fixes**:
  - `BattleMenuView.cs`: excluded `_top * 4096` from `scope` on reordered gear lists and anchored `visualDisplayCursor` to `_commands.Pending`.
  - `MenuList.cs`: extracted `NextPumpScan` with progress-based stall timeout (resets `_lastRequest` whenever distance to target decreases).
  - `ShopModel.cs` & `ShopView.cs`: threaded `pendingRowTarget` into `ShopModel.Build` to keep highlight and window anchored on the pending row during reordered walks.
- **Failing-first tests** (`EquipmentMarksTests.cs`):
  - `BattleGearListWalkToPinnedFavouritePastMaxRowsDoesNotAbortOnScroll`
  - `MenuListLongWalkDoesNotTimeOutWhileMakingProgress`
  - `ShopModelReorderedWalkKeepsHighlightAnchoredOnPendingTarget`

### 3. Per-Save Isolation (Classic Load Slot/Cancel, New Game) & Lua API 22 Budget
- **Commit**: `a35a800d7` — `lane(equip-marks): isolate new game, fix Classic load slot/cancel, budget API 22`
- **Findings**:
  1. **Classic Load used viewport row `0..4` and switched on Cancel**: `SaveLoadView` read `s.Menus.SaveCursor` (`0..4`) instead of the actual file slot number, and treated state `0x0d` (Yes/No prompt) as confirmed even if the player picked No and returned to `0x0c`.
  2. **New Game inherited / shared marks**: Returning to Title did not clear in-memory marks, and `EnsureDefaultIdentity("session-...")` persisted/reloaded a shared file across unsaved New Games.
  3. **LoadPack key collision & temp-file cleanup**: `SaveKeyForLoadPack` could collide on paths with the same stem; atomic write used a fixed `.tmp` suffix without cleanup on failure.
  4. **Missing Lua API 22 budget charges**: `ModHost.Api22.cs` did not charge `m.Budget` on `get`/`all`/`counts` or cache rebuild.
- **Fixes**:
  - `FlashScreens.cs` & `SaveLoadView.cs`: parsed true `SlotNumber` from `SaveItem` (`0` for `Auto-Save` in `arg10`, else digits in `arg1`), read selected row via `flash.Focus` / `SaveTop + SaveCursor`, and only confirmed Classic load on `0x0e`/`0x0f` (resetting on `0x0c`/`0x10`).
  - `GameHost.cs`, `EquipmentPage.cs`, `ShopView.cs`, `EquipmentMarksStore.cs`: cleared in-memory marks on entering Title (`PcMenuRouting.TitleMap`), removed shared `EnsureDefaultIdentity` file persistence for unsaved New Games (marks stay in memory until saved), added collision-free hashed `SaveKeyForLoadPack`, and used unique temp filenames with error cleanup.
  - `ModHost.Api22.cs`: added `m.Budget.Charge(...)` to `get`/`all`/`counts` and cache rebuild.
- **Failing-first tests** (`EquipmentMarksTests.cs`):
  - `ClassicLoadCancelDoesNotSwitchSaveIdentityAndUsesTrueFileSlot`
  - `NewGameDoesNotPersistOrReloadSharedSessionFile`
  - `EditorRealDataGuardRejectsWritesOutsideTempFolder`
  - `ReconcileUnchangedAllocatesZeroBytes` (`Allocations.LeastBytes` verified 0 B when unchanged)

### 4. Key Binding Conflicts & Stale Hover
- **Commit**: `bbd062834` — `lane(equip-marks): reject menu-nav conflicts on EquipMark and clear stale hover`
- **Findings**:
  1. `FfxuScope.EquipMenu` allowed rebinding `EquipMark` onto active Gameplay menu-navigation keys (Up/Down/Confirm/Cancel/L1/R1/Enter) because `ScopesOverlap` only checked exact scope matches.
  2. `EquipmentPage` kept stale `_hoveredGameIndex` across cursor moves and did not guard `ReadMarkInput` when a text field was focused or target `_state.ListCursor` consistently when `_state.ListOpen`.
- **Fixes**:
  - `FfxuKeys.cs`: added `EquipMenuGameHolder` so `FfxuScope.EquipMenu` keeps default `Key.Z` (Square) and free keys while rejecting Gameplay menu-nav/Confirm/Cancel/L1/R1/Enter bindings.
  - `EquipmentPage.cs`: cleared `_hoveredGameIndex` on cursor change, guarded `ReadMarkInput` with `FfxuKeys.TextFieldFocused()`, and targeted `_state.ListCursor` when `_state.ListOpen`.
- **Failing-first test** (`EquipmentMarksTests.cs`):
  - `EquipMarkConflictAllowsSquareDefaultButRejectsMenuNavigationKeys`

### 5. Equipment Slot Card Clipping at 200% UI Scale
- **Commit**: `e965063e5` — `lane(equip-marks): prevent Equipment slot card clipping at 200% UI scale`
- **Findings**:
  - At `--ui-scale=200` (clamped by `InterfaceScale` to 162% in landscape, logical `988×556` at 16:9 and `1317×556` at 21:9), `.equip-panel` `max-height: 92%` (`511.5px`) combined with fixed `height: 132px; flex-shrink: 0;` on `.equip-slot-card` caused the Armour card to extend down and overlap `.equip-footer`.
- **Fixes**:
  - `ffxu-equipment.uss`: changed `.equip-slot-card` to `flex: 1 1 0; min-height: 104px; max-height: 132px; overflow: hidden;` and `.equip-slot-abilities` `min-height: 36px`. Keeps the exact 132px steady card height at 85/100/125% and 4:3 while shrinking cleanly with zero overlap at 200% across 16:9, 21:9, and 4:3.
- **Failing-first tests** (`EquipmentMarksSteadySizeTests.cs`):
  - `EquipAndShopSteadyAndUnclippedAcrossScalesAndAspects` (all 12 combinations: 16:9 / 21:9 / 4:3 × 85 / 100 / 125 / 200%)
  - `StatusAndOverdrivePagesKeepSteadyPanelHeightsAcrossSubPages`

---

## Checks Run (at reviewed head `e965063e5`)

1. **Native plugin build & install** (at `df467f99b`, unchanged since):
   - `tools/native.sh build linux && tools/native.sh install-unity linux` — **PASS**.
2. **Unity compile check**:
   - `tools/unity.sh check` — **PASS** (`FFXU compile ok`).
3. **EditMode test suite**:
   - `tools/unity.sh test EditMode "EquipmentMarks|Equipment|Shop|BattleMenu|BattleEnd|FieldMenu|MenuList|Modding|SaveLoad|Saves|FfxuKeys|Controls|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`
   - **PASS**: **464 passed, 0 failed, 3 skipped** (3 pre-existing game-dir / primer-scan-dir environment skips).
4. **Linux player build**:
   - `tools/unity.sh build linux64` — **PASS** (`Succeeded (0 errors)`, `no imported level in the build`).
5. **Live self-test run 1 (`x-boss`, ×1 speed, 16:9 `1600×900`, `--ui-scale=200`, devsave 55)**:
   - Run ID `20261215-205511-3311459` (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/equip-marks-review`): **PASS** (exit 0, 0 log-scan errors).
   - Steady heights: Equipment `511.1` across Weapon/Armour slots & lists in both Remastered and Classic (`span=0.0`); Shop `buy=522.2 sell=522.2 diff=0.0`.
   - Reload persistence OK (`key=dev-55, count=4`); favourite protection OK; sell-all `sold=2 (equipUsed 77->75, expected 2) gil=+528 (expected +528) remainingMarked=0`; battle weapon list `rows=6 row0=Favourite hasForSale=True`.
6. **Live self-test run 2 (`x-boss`, ×4 speed, 4:3 `1280×960`, `--ui-scale=100`, devsave 55)**:
   - Run ID `20261215-205513-3312689` (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/equip-marks-review`): **PASS** (exit 0, 0 log-scan errors).
   - Steady heights: Equipment `680.0` across Weapon/Armour slots & lists in both Remastered and Classic (`span=0.0`); Shop `buy=640.0 sell=640.0 diff=0.0`.
   - Reload persistence OK (`key=dev-55, count=4`); favourite protection OK; sell-all `sold=2 (equipUsed 77->75, expected 2) gil=+528 (expected +528) remainingMarked=0`; battle weapon list `rows=6 row0=Favourite hasForSale=True`.
7. **Regression sweep (`x-left`)**:
   - `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/equip-marks-review tools/xleft.sh --host x-left sweep 7 15 27` — **PASS (3/3)**:
     - Save `7`: PASS, checkpoint `matched=True`, mean RGB diff `9.184` (20.4 s)
     - Save `15`: PASS, checkpoint `matched=True`, mean RGB diff `6.893` (23.1 s)
     - Save `27`: PASS, checkpoint `matched=True`, mean RGB diff `6.681` (21.0 s)
     - Median / worst mean RGB difference: `6.893 / 9.184` (within `12/255`).
8. **Run folder cleanup**:
   - Cleaned `/data/shared/ffxu-runs/equip-marks-review` on both `x-left` and `x-boss` (`clean --all`).

---

## Screenshots Inspected

- **Lane's shots** (`.scratch/equip-marks/shots/`, 16:9 and 21:9 at 100% UI scale):
  - `16x9-01-equip-marked-remastered.png`, `16x9-02-equip-marked-classic.png`, `21x9-01-equip-marked-remastered.png`: Equipment list shows `$` and `★` badges, unmarked `·` chips, Compare card, 3D weapon preview, and `Z Mark (Sale/Fav)` footer hint cleanly at 16:9 and 21:9 in Remastered and Classic looks.
  - `16x9-03-shop-sell-remastered.png`, `16x9-04-shop-sell-classic.png`, `16x9-05-shop-fav-guard.png`, `16x9-06-shop-sell-marked-confirm.png`, `16x9-07-shop-after-sell-marked.png`, `21x9-03-shop-sell-remastered.png`, `21x9-06-shop-sell-marked-confirm.png`: `★ Switch Hitter (Wakka)` pinned first, `Sell Marked (2)` enabled, Favourite guard modal and Sell-All confirm modal default to `No` with exact gil preview (`+56 Gil` / `+528 Gil`), post-sale screen shows `Gear 75/200`, `66,848 Gil`, worn `$ [E] Scout (Wakka)` preserved, and `Sell Marked` disabled.
  - `16x9-08-battle-weapon-remastered.png`, `16x9-09-battle-weapon-classic.png`, `21x9-08-battle-weapon-remastered.png`, `21x9-09-battle-weapon-classic.png`: `★ M-Steel` pinned at row 0 and `$ Twilight Steel` at row 1 with adjacent Gear Compare card. (Pre-existing Classic toggle quirk noted in Follow-ups below.)
- **Review's live shots** (captured at `e965063e5` before cleaning run folders):
  - `16x9-s200-x1-00b-equip-armour-remastered.png`, `16x9-s200-x1-01-equip-marked-remastered.png`, `16x9-s200-x1-02-equip-marked-classic.png`: Confirms our 200% UI scale fix — Weapon and Armour slot cards fit cleanly above the footer with zero overlap or clipping in both Remastered and Classic looks.
  - `16x9-s200-x1-03-shop-sell-remastered.png`, `16x9-s200-x1-05-shop-fav-guard.png`, `16x9-s200-x1-06-shop-sell-marked-confirm.png`, `16x9-s200-x1-08-battle-weapon-remastered.png`: Shop Sell list, Favourite guard modal, Sell-All confirm modal, and Battle Weapon list + Gear Compare are all legible and unclipped at 200% UI scale.
  - `4x3-s100-x4-01-equip-marked-remastered.png`, `4x3-s100-x4-03-shop-sell-remastered.png`, `4x3-s100-x4-04-shop-sell-classic.png`, `4x3-s100-x4-07-shop-after-sell-marked.png`, `4x3-s100-x4-08-battle-weapon-remastered.png`: Confirms 4:3 layout balance and exact ×4 speed Sell-All outcome (`Gear 75/200`, `66,848 Gil`, worn `$ [E] Scout` retained, `Sell Marked` disabled).

---

## Follow-ups (Non-blocking)

1. **Reconcile marks before battle if the player sorted gear via `Items › Equipment › Sort` without opening Equip or Shop in between**: `BattleMenuView` currently looks up marks by current `GearSlot` without invoking `EquipmentMarksStore.Reconcile`; adding a cheap reconcile when entering the battle gear submenu (or when `EquipmentState` changes) will cover the sort-then-immediate-battle path too.
2. **Pre-existing `BattleMenuView` live Classic look switch**: In `*-09-battle-weapon-classic.png`, toggling F7 to Classic look switches the Gear Compare card to Classic navy while the main Battle command panel stays Remastered teal (pre-existing behavior outside B391's scope).
