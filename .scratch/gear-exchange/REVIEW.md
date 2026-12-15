land with follow-ups
reviewed head 81877f7a9

# Review of B386 gear-exchange (Gemini 4 Neon, high)

Implementer head: `d1614c9bb` (reported `ready af908bd65`). This review added three commits on
`lane/gear-exchange`: `911cdf0d6` (merge of `ffxu-dev`), `bf5ecb3a2` (input conflicts, stuck hover,
and post-swap won cursor alignment), and `81877f7a9` (`.br-short` leak, borderline inline-detail
oscillation, steady-state scrollbar writes, and zero-alloc / 20-battle `SkinMirrorCull` soak tests).
Review screenshots (12 PNGs) are kept in `.scratch/gear-exchange/review-shots/` (untracked).

## Findings and fixes

1. **Fixed (`bf5ecb3a2`): scrollbar and `↑/↓ more` clicks triggered side-switch `LeftKey`, wheel
   fought scrollbar drag, inactive held-row clicks queued a walk+confirm, and click+key on one
   frame could double-input.**
   - `BattleEndView.OnClick` is registered on `_panel` with `TrickleDown.TrickleDown`, so clicking
     `_above`, `_below`, or `_heldScrollBar.Track` while `_side == 1` hit `_heldColumn.worldBound`
     and sent `LeftKey`.
   - `_heldColumn`'s `WheelEvent` stepped `_heldViewTop` even while dragging `_heldScrollBar`
     (and without checking `Pause.Blocking`).
   - `_held.Present` passed `_onHeldRowClick` even when `!_heldActive`, so clicking a held row
     while `_side == 1` fired both `OnClick` (`LeftKey`) and `OnHeldRowClick` (queuing
     `_heldWalkTarget` + `ConfirmKey`), disagreeing with `_gear` (`_otherSide`) and the on-screen
     hint.
   - `OnClick`, `OnHeldRowClick`, and `PumpHeldWalk` did not check keyboard/gamepad input
     (`PlayerActedThisFrame`), did not use `TapUpdatesIfIdle`, did not clear queued walk taps when
     the player took over between 30 Hz snapshots (in `TickOpen`), and left `_gear.GameMenuOpen`
     unset.
   - **Fix:** Exposed `MenuScrollBar.IsDragging` and `MenuList.ClearIntent()`, ignored
     scrollbar/`↑/↓ more` clicks in `OnClick` and wheel during drag/pause, gated `_held` clicks on
     `_heldActive`, wired `PlayerActedThisFrame()` (in `OnClick`, `OnHeldRowClick`, `PumpHeldWalk`,
     and `TickOpen`), switched taps to `TapUpdatesIfIdle` with walk-tap cleanup, and set
     `_gear.GameMenuOpen`.
   - **Fail-first tests (`BattleEndGearExchangeTests`):**
     `WheelDuringScrollbarDragDoesNotFightDrag` (failed: `75 != 74`),
     `ClickingInactiveHeldRowDoesNotQueueWalkAndConfirm` (failed: `_heldWalkTarget == 2 != -1`),
     and `ScrollControlsIgnoreSideSwitchAndClickPlusKeyNeverDoubleInputs`.

2. **Fixed (`bf5ecb3a2`): scope change left hover stuck on `_held`, keyboard cursor movement did
   not release hover, and post-swap empty won slots shifted drawn vs game cursor.**
   - `MenuList.Present` reset `_pointerRow = -1` on `_scope != scope` without calling
     `HoverChanged?.Invoke(-1)`, so a subsequent `PointerLeaveEvent` saw `_pointerRow != i` and
     never cleared `_heldHoverRow`. `_held.Root` also had no `PointerLeaveEvent`, and moving the
     held/won cursor via keys/pad did not clear idle mouse hover.
   - When swapping won slot 0 into an empty held slot (`Used == false` while slot 1 stays
     `Used == true`), skipping `!g.Used` in `_gearNames` shifted slot 1 to visual row 0 while
     `e.CursorWon` stayed in game slot indices (`0..5`), breaking game/drawn cursor agreement.
   - **Fix:** Notified `HoverChanged?.Invoke(-1)` on scope change in `MenuList.Present`, added
     `PointerLeaveEvent` on `_held.Root`, cleared hover when keyboard/pad cursors move, and kept
     `!g.Used` slots in `_gearNames` as `"Empty slot"` during `_exchange`.
   - **Fail-first test:** `ScopeChangeClearsHoverAndWonCursorMatchesGameIndexAfterEmptySlotSwap`
     (failed before fix: stuck on `"Held Piece 2"` instead of `"Held Piece 3"`).

3. **Fixed (`81877f7a9`): `.br-short` leaked from short-viewport exchanges into normal results,
   borderline inline-detail heights oscillated at 30 Hz, and `MenuScrollBar.Apply` dirtied thumb
   styles every snapshot.**
   - `SyncShortViewport` was only called while `_exchange` was true and was never reset in
     `Restart()` or on leaving exchange, leaving `.br-short` and `8px` vertical padding active on
     subsequent normal spoils/AP/items screens.
   - In `RefreshHeldFit`, `detailH` reset to `InlineDetailEstH` (`126f`) whenever `_heldDetail`
     and `_wonDetail` hid; on a borderline viewport where `126f` fit 3 rows (`_inlineDetails = true`)
     but the laid-out detail box was taller (fitting only 2 rows -> `_inlineDetails = false`),
     hiding the detail box dropped `detailH` back to `126f` on the next render, causing 20/20
     inline<->floating flips.
   - `MenuScrollBar.Apply` wrote `Thumb.style.height` and `Thumb.style.top` unconditionally on
     every `Render` even when unchanged.
   - **Fix:** Cleared `SyncShortViewport(0f)` in `Restart()` and when `!_exchange`, latched
     `_measuredInlineDetailH` per exchange/viewport/look, and dirty-checked `MenuScrollBar.Apply`.
   - **Fail-first tests:** `ShortViewportClassClearsWhenLeavingExchangeOrReopeningNormalResults`
     (failed before fix: `.br-short` stayed `True`),
     `BorderlineInlineDetailHeightDoesNotOscillateBetweenInlineAndFloatingCard` (failed before fix:
     20 flips in 20 steps), plus
     `SteadyStateExchangeAllocatesZeroBytesPerFrameAndMirrorCullHasNoLeaksOver20Battles`.

## Verified areas

- **Game truth (`spoil_gear.rs`, `abi/battle.rs`, `ffx_unity_battle.h`, `FfxGame.Battle.cs`):**
  Checked against `upstream/ffx-rust` (`tk_btl_end_init`, `tk_btl_end_ctrl`,
  `ms_exchange_save_weapon`, `menu_shop_weapon_sell_price`). Addresses match (`MENU_MAIN_MASK`
  `0x0184_08ec` bit `0x20000`, `END_GEAR_FULL` `0x0186_a184`, `END_GEAR_COUNT` `0x0186_a188`,
  `END_GEAR_LIST` `0x025c_c580`). `END_GEAR_COUNT` is clamped to `0..=200` (`MAX_HELD_GEAR`),
  null `list` and `!open` / `END_GEAR_FULL == 0` clear and return 0, `spoil_gear::reset()` clears
  both won and held buffers on stop, and `ffxu_battle_end_held_gear` rejects null/short buffers
  with `-1` and writes whole 24-byte LE records matching `WonGearCard.Read`. Sell prices use
  `GearPrices::sell_price(r[3], r[0xb], abilities)` from `arms_rate.bin` / shop refresh (0 on
  `flags & 0xd != 0`, matching `MenuShop_WeaponSellPrice`). All exchange actions go through
  DirectInput scan codes (`Confirm`, `Cancel`, `Select`, arrows, `L2`/`R2`); guest memory is never
  written. Native code was not modified; `nm -D` confirmed `ffxu_battle_end_held_gear` is exported
  in the installed `libffx_unity_core.so`.
- **Mirror cull (`SpoilsModelStage`, `ReserveGearStage`, `LoadingView`):**
  All three sync `SkinMirrorCull`, resync cached draw lists when `LocalRevision` /
  `SkinMirrorCull.MaterialRevision` bumps (and on `StageDetailSync` swaps), and dispose clones on
  clear/release/spare-drop/dispose. Verified dynamic flip resync and 0 leaked `(MirrorCull)`
  materials across 20 battle cycles for all three stages.
- **Steady-state cost:**
  Verified 0 bytes/frame via `AllocCounter` (`Allocations.LeastBytes` over 60 `Render`+`Tick`
  frames) on exchange with 154 held items while scrolled and hovered.

## Checks run

- `tools/unity.sh check` -> `FFXU compile ok` (0 errors).
- `tools/unity.sh test EditMode "BattleEnd|Spoils|GearCompare|Results|Mirror|Reserve"` ->
  **254/254 passed, 0 failed, 0 skipped** (including all 21 tests in `BattleEndGearExchangeTests`).
- `python3 -I tools/check-privacy.py` -> `privacy: clean`.
- `tools/unity.sh build linux64` -> `FFXU build linux64: Succeeded (0 errors)`.
- Live `--selftest-gear-exchange --devsave=79 --battle=17,0,1 --assume-focus` on `x-boss --headless`
  with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/gear-exchange-review`:
  - Remastered 16:9 (`1600×900`): `PASS (heldRecords=154, visibleRows=6, scroll=0->14, cursor=0->2)`, 0 log-scan errors.
  - Remastered 21:9 (`2133×900`): `PASS (heldRecords=154, visibleRows=6, scroll=0->14, cursor=0->2)`, 0 log-scan errors.
  - Classic 16:9 (`1600×900`): `PASS (heldRecords=154, visibleRows=6, scroll=0->14, cursor=0->2)`, 0 log-scan errors.
  - Classic 21:9 (`2133×900`): `PASS (heldRecords=154, visibleRows=6, scroll=0->14, cursor=0->2)`, 0 log-scan errors.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/gear-exchange-review tools/xleft.sh --host x-left sweep 7 15 27`:
  - `7`: PASS, checkpoint matched=True, mean=9.263, 20.7 s
  - `15`: PASS, checkpoint matched=True, mean=6.895, 23.0 s
  - `27`: PASS, checkpoint matched=True, mean=6.681, 20.7 s
  - Summary: **3/3 PASS; 3/3 exact map/update matches; 3/3 within 12/255; median / worst mean RGB diff 6.895 / 9.263**.

## Pictures inspected

Inspected all 12 implementer shots (`.scratch/gear-exchange/shots/`) and 12 fresh post-fix review
shots (`.scratch/gear-exchange/review-shots/`):

- `01-exchange-hover-{remastered,classic}-{16x9,21x9}.png`: 6 whole held rows (`Twilight Steel`..
  `Switch Hitter`) with cursor `▸` on row 0, slot dots, gil sell prices (blank on unsellable
  `Brotherhood`), character + `(E)` worn tags, `"↓ 148 more"` strictly below row 6, proportional
  scrollbar, hovered `Hunter's Spear` inline detail on left (`Sells for 3,937 G`,
  `Weapon · worn by Kimahri`, 3 abilities) beside `Ice Brand` inline detail and 3D tile on right.
- `02-exchange-scrolled-{remastered,classic}-{16x9,21x9}.png`: scrolled +14 notches (`"↑ 14 more"`
  above `Noxious Cait Sith`, `"↓ 134 more"` below `White Armguard`, scrollbar thumb shifted down),
  hovered `Tri-Steel` showing 4 abilities in 2×2 grid (`Sells for 2,812 G`), zero clipping/overlap.
- `03-exchange-w088-{remastered,classic}-{16x9,21x9}.png`: `Soft Armguard` (`w088`) and skinned
  `Armlet` (`w080`) drawn cleanly right-side-out in the 3D tray below `Soft Armguard`'s inline
  detail card, with hovered `Red Armlet` detail on the left and Classic indigo / Remastered
  sea-glass palettes matching their looks.

## Follow-ups (non-blocking)

1. `native/ffx-unity-core/src/spoil_gear.rs` (`#[cfg(test)]`): remove the unused `save_bag0` local
   in `held_gear_reads_exchange_list_only_when_full_and_uses_same_record_format` and add explicit
   unit assertions for `read_held` when `BATTLE_END_BIT == 0`, `END_GEAR_LIST == 0`, and
   `END_GEAR_COUNT` outside `0..=200`.
2. From the lane's gear-model census: 9 translucent Yuna/Lulu rings/bangles (`w073`–`w075`,
   `w090`–`w094`, `w103`) have 73–100% semi-transparent texels below `CardCoreCut = 0.9` on
   `TwoPassCard` (separate shader/material lane if needed).

## Cleanup

Cleaned `/data/shared/ffxu-runs/gear-exchange-review` on both `x-boss` (`294M`) and `x-left`
(`295M`), and removed `.build/player`, `.scratch/xleft`, `.scratch/sweep`, and temp Unity logs/XMLs.
Kept `.scratch/gear-exchange/review-shots/` (12 cited PNGs) beside the lane's `shots/`.
