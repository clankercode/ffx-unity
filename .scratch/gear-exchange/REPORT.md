ready af908bd65

# Lane B386 `gear-exchange` Report

## Causes and evidence

1. **Clipped last held row & overlapping `"↓ N more"` (owner report `1208_sins04`):**
   - In `ffxu-battle-results.uss`, `.br-col-held` used `position: absolute; left/right/top/bottom: 0`. When `_normalCols` hid during exchange (`exLayout >= 0.5`), `_leftPane` had zero intrinsic height, so releasing `_spoils.style.height` collapsed `_spoils` to `_gearColumn`'s height (~240 px for 1 won piece). Inside `_heldColumn`, `_held.Root` had `flex-shrink: 1; overflow: visible`, so Yoga shrank `_held.Root`, laid `_below` (`"↓ 144 more"`) directly over row 5, and clipped row 6 in half.
2. **Rapid scroll flicker between adjacent rows (owner report `1210_sins04`):**
   - `_held` (`MenuList`) kept default `HoverSelects = true`. Mouse wheel queued `Down`/`Up` taps via `BattleEndView.Pump` while `PointerMoveEvent` on rows called `_held.Select(i, false)`, walking `_held._intent` in the opposite direction back toward the hovered row (captured in `1210_sins04`: pointer on row 2 while cursor `▸` was on row 3).
3. **Missing held row facts & missing details on both sides (owner reports `1209_sins04`, `1211_sins04`):**
   - `BattleView.Gear` (`FXBV`) only exposed id/name/in_use/flags/character/worn_by (no slots, abilities, stats, formula, or `arms_rate.bin` sell price), and `_held` did not use `GearRowParts` or `.ui-count`.
   - Floating `_card` only opened when `wonActive` or hovering `_gear`, so on entering exchange (`side == 0`) neither column displayed details.
4. **Inside-out gear & B372 follow-up (b) (owner report `1207_sins04`):**
   - `SpoilsModelStage`, `ReserveGearStage`, and `LoadingView` were not wired to B372's `SkinMirrorCull`, leaving mirrored skinned gear or showcase models with `CullMode.Back` instead of `CullMode.Front`.
   - Census of all **79/79** `chr/wep/wNNN` gear models (exported via `ffx-import`): **20 skinned** (`w011`, `w031`–`w036`, `w051`–`w056`, `w061`–`w065`, `w080`, `w082`, `w083`), **59 rigid**; **0** negative-scale nodes, **0** negative-det IBMs, **0** inverted windings vs vertex normals, **0** `cull: BACK`/`front_ccw: true` materials (`w036` has 4 `cull: NONE`, all others `CullMode.Back`). Soft Armguard (`w088`) is rigid (`MeshRenderer`), 88 tris, 100% coplanar-twinned double-walled curved forearm guard with open arm-side X-straps (`Mesh 1`), which draws cleanly right-side-out in `SpoilsModelStage` (with defensive `cmd.SetInvertCulling(false)`). Census note for future work: 9 translucent Yuna/Lulu rings/bangles (`w073`–`w075`, `w090`–`w094`, `w103`) have 73–100% semi-transparent texels below `CardCoreCut = 0.9` on `TwoPassCard`.

## Fixes and commits

- **`5241fb97f` (`lane(gear-exchange): expose held gear records for battle results`):** Added `ffxu_battle_end_held_gear` (`spoil_gear.rs`, `abi/battle.rs`, `ffx_unity_battle.h`, `FfxGame.Battle.cs`), reading up to 200 held records from `END_GEAR_LIST` in the same 24-byte `SpoilGear` (`WonGearCard.Record`) layout as `ffxu_battle_end_gear`.
- **`1f49ef0a5` (`lane(gear-exchange): wire SkinMirrorCull to spoils, reserve and loading`):** Wired `SkinMirrorCull` (and revision resync + disposal) into `SpoilsModelStage`, `ReserveGearStage` (`maybeBoneMirrored: p.Follow.Count > 0`), and `LoadingView` (including spare adoption), plus defensive `cmd.SetInvertCulling(false)` in `SpoilsModelStage.BuildCommands`.
- **`af908bd65` (`lane(gear-exchange): fix row fit, scroll flicker, row facts and details`):**
  - Moved `.br-col-held` into normal flex flow with `.br-col-held > * { flex-shrink: 0; }`, added `ComputeHeldFit` + `.br-short` compact chrome (`rootH < 580`) and exact `_heldBox`/`_heldListRow` height (`_heldVisibleRows * heldRowH`) so only whole rows appear and `↑/↓ N more` never overlap rows across 16:9 / 21:9 / 4:3 and UI scale 1–2.
  - Set `HoverSelects = false` on `_held` and `_gear`, drove visual scrolling via `FieldMenu.ListWindow` + `MenuScrollBar` (±1 step per wheel notch, direct scrollbar drag, pin only when game cursor changes), and walked explicit held clicks via `ExchangeHeldStep` (L2/R2 6-row jumps + Up/Down + Confirm).
  - Wired `GearRowParts` and `.ui-count` (with `(E)` for worn gear) to `#spoils-held` so held rows match won rows.
  - Refactored details into one shared `GearDetailPanel` (reusing `WonGearCard` + `SellValue`) rendered inline in both columns during exchange with 2 explicit ability rows (`.br-detail-ab-row`, avoiding Yoga `flex-wrap` double-height) and `.br-classic` styling matching `.gc-classic`, falling back to floating `_card` on very short viewports.
  - Added EditMode tests (`BattleEndGearExchangeTests.cs`), live self-test (`GearExchangeSelfTest.cs`, `--selftest-gear-exchange`), and `docs/dev-tools.md` entry.

## Lua note

Work stayed in C#/Rust because `BattleEndView`, `SpoilsModelStage`, `ReserveGearStage`, and `LoadingView` are core UI Toolkit/CommandBuffer battle-results views backed by native snapshot/spoil-gear buffers; nothing here is a mod-layer widget.

## Fail-first tests and checks

- **Fail-first (`BattleEndGearExchangeTests` before fixes):** 9/9 failed as expected — all 5 aspect/scale fit cases (`1600×900`, `2133×900`, `1600×1200`, `984×554`, `800×450`) failed with `_below` overlapping row 0, `HeldListDisablesHoverSelectAndWheelMovesExactlyOneStepPerNotch` failed with `_held.HoverSelects == True`, and all 3 `SkinMirrorCull` tests (`SpoilsModelStage`, `ReserveGearStage`, `LoadingView`) failed with `_Cull == Back`.
- **Native checks:** `tools/native.sh test` (all passed, 0 game-gated skipped), `tools/native.sh clippy` (0 warnings), `tools/native.sh build linux && install-unity linux` (`nm -D` verified `ffxu_battle_end_held_gear` exported in `libffx_unity_core.so`).
- **Unity compile & EditMode:** `tools/unity.sh check` (`FFXU compile ok`, 0 errors); `tools/unity.sh test EditMode "BattleEnd|Spoils|GearCompare|Results|Mirror|Reserve"` — **247/247 passed, 0 failed, 0 skipped** (including all 14 tests in `BattleEndGearExchangeTests`).
- **Privacy:** `python3 -I tools/check-privacy.py` -> `privacy: clean`.
- **Equipment-full devsave method (`--selftest-gear-exchange --devsave=79 --battle=17,0,1`):** Boots developer save 79, packs it via `RequestSavePack`/`TakeSavePack`, clones its real equipment records across all empty slots in `g_Equipment` (save offset `0x44dc`, 200 × 22 B, clearing `worn_by = 0xff`), recomputes `SaveLibrary.Crc` (`+0x1a` / `+0x64f4`), reloads via `RequestSaveLoad`, and fights Luca Garuda (`17,0,1`) into the live `TkBtlEndCtrl` Gear exchange screen (154 exchangeable items in `END_GEAR_LIST`, 154/154 native records).
- **Live self-test runs (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/gear-exchange`, `x-boss --headless`):**
  - Remastered 16:9 (`1600×900`): `PASS (heldRecords=154, visibleRows=6, scroll=0->14, cursor=0->2, look=remastered, aspect=16x9)`, 0 log-scan errors.
  - Classic 16:9 (`1600×900`): `PASS (heldRecords=154, visibleRows=6, scroll=0->14, cursor=0->2, look=classic, aspect=16x9)`, 0 log-scan errors.
  - Remastered 21:9 (`2133×900`): `PASS (heldRecords=154, visibleRows=6, scroll=0->14, cursor=0->2, look=remastered, aspect=21x9)`, 0 log-scan errors.
  - Classic 21:9 (`2133×900`): `PASS (heldRecords=154, visibleRows=6, scroll=0->14, cursor=0->2, look=classic, aspect=21x9)`, 0 log-scan errors.
- **Exact required sweep (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/gear-exchange tools/xleft.sh --host x-left sweep 7 15 27`):**
  - `7`: PASS, checkpoint matched=True, mean=9.221, 20.0 s
  - `15`: PASS, checkpoint matched=True, mean=6.891, 23.5 s
  - `27`: PASS, checkpoint matched=True, mean=6.68, 21.1 s
  - Summary: **3/3 PASS; 3/3 exact map/update matches; 3/3 within 12/255; median / worst mean RGB diff 6.891 / 9.221** (67 s total).

## Pictures inspected (`.scratch/gear-exchange/shots/`)

All 12 screenshots were personally inspected via `read_file`:
- `01-exchange-hover-remastered-16x9.png`, `01-exchange-hover-remastered-21x9.png`: 6 whole held rows (`Twilight Steel`..`Switch Hitter`) with slot dots, gil sell prices, and character (+ `(E)` worn tag), `"↓ 148 more"` strictly below row 6, proportional scrollbar, hovered `Hunter's Spear` inline detail on left (`Sells for 3,937 G`, `Weapon · worn by Kimahri`, 3 abilities) alongside `Ice Brand` inline detail and 3D model on right over Remastered glass backdrop.
- `02-exchange-scrolled-remastered-16x9.png`, `02-exchange-scrolled-remastered-21x9.png`: Scrolled +14 notches (`"↑ 14 more"` above `Noxious Cait Sith`, `"↓ 134 more"` below `White Armguard`, thumb shifted down), hovered `Tri-Steel` showing 4 abilities in tight 2×2 grid (`Sells for 2,812 G`), zero clipping or overlap.
- `03-exchange-w088-remastered-16x9.png`, `03-exchange-w088-remastered-21x9.png`: `Soft Armguard` (`w088`, `••○○ 2,718 G Wakka`) and skinned `Armlet` (`w080`, `••• 4,250 G Kimahri`) cleanly rendered right-side-out in the 3D tray below `Soft Armguard`'s inline detail card, with `Red Armlet` detail on the left.
- `01-exchange-hover-classic-16x9.png`, `01-exchange-hover-classic-21x9.png`, `02-exchange-scrolled-classic-16x9.png`, `02-exchange-scrolled-classic-21x9.png`, `03-exchange-w088-classic-16x9.png`, `03-exchange-w088-classic-21x9.png`: Same layout, row facts, scrolling, details, and `w088`/`w080` 3D tiles rendered with Classic indigo detail boxes (`rgba(10,14,40,0.94)`, `#8a8fb8` borders, `#fff27a` sell price, indigo scrollbar) over the Classic sea-glass gradient.

## Timings, cost and cleanup

- Native test+clippy+build+install: 7m38s; EditMode (247 tests): 77s; cold full Linux player build: 8m16s (logged `MossMap`/`PathMap` shader-variant observation in main `.scratch/build-waits/gear-exchange.md`); warm rebuild: 54s; live runs: ~46s each; sweep `7 15 27`: 67s.
- No steady-state per-frame allocations added (all owner/worn strings, `GearRowParts`, and `GearDetailPanel` text cached by record/value equality).
- Cleaned both `x-boss` (`297M`) and `x-left` (`398M`) via `tools/xleft.sh clean --all`, and removed `.build/player`, `.scratch/xleft`, `.scratch/sweep`, and temporary Unity logs/XMLs.
- Left in `.scratch/gear-exchange/`: `PROMPT.md`, `REPORT.md`, and `shots/` (12 cited PNGs, 3.3 MB total).
