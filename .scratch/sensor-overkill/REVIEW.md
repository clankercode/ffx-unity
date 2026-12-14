land with follow-ups
reviewed head 7ba93f313

# Independent Review: B319 `sensor-overkill`

Reviewed submission `162710673` (report `c53f94ce2`) in `/data/projects/ffx-unity-wt/sensor-overkill` (`lane/sensor-overkill`), merged `ffxu-dev` (`2436b4189`, `7ba93f313`), inspected all 8 implementer screenshots, verified the overkill rule in `upstream/ffx-rust`, audited packing/visibility/allocations/tests, fixed all findings in 3 atomic commits through `a8ebb2418` (merged to `7ba93f313`), and verified native checks, EditMode tests, fresh live screenshots in both looks, and the developer-save sweep on `x-left`.

## Findings (in `162710673`)

1. **Blank 20 px top gap and phantom empty Sensor box when `NO_OVERKILL` is set or threshold is 0 (`SensorView.cs`):**
   - `RenderTargetHelp` kept `_overkillRow` visible (`Ui.Show(_overkillRow, showInfo)`) with empty `height: 16px` labels + `margin-bottom: 4px` even when `overkill == 0` / `NO_OVERKILL`, creating a 20 px dead void at the top of the Sensor box.
   - `hasMeta` unconditionally included `showInfo`, causing an empty 388×62 box with zero text to appear when `NO_OVERKILL`/0 coincided with no affinities, statuses, enemy OD, or help text.
   - `ClearTargetHelp` did not hide `_overkillRow`, and neither `RenderTargetHelp` nor `RenderScan` gated defensively on `!sensor.NoOverkill`.
   - A read-only census of all 361 monster kernel records confirmed `0` monsters have `stats.overkill == 0`, and a read-only scan of all 1,785 battle/monster/event scripts confirmed `NO_OVERKILL` (`BtlSetFlag(20, 1)`) is battle-wide (used only in `testbattle.ebp` / battle debug option `0xd1`). Hiding `_overkillRow` when `!hasOverkill` therefore never causes height jumps in normal battles while removing the blank gap and empty box when there is no overkill line.
2. **Scan popup stat row overflow risk at endgame stats (`ffxu-battle.uss`, `SensorView.cs`, `SensorOverkillLayoutTests.cs`):**
   - `.scan-stat` applied `margin-right: 24px` to all three stats including `OVERKILL`, risking right-edge overflow into `.scan-right` for `STR 255 / MAG 255 / OVERKILL 99999` inside `.scan-left` (323 px inner width).
   - `SensorOverkillLayoutTests.ScanStatRowHoldsStrMagicAndOverkillInItsColumn` only checked `stats.layout.width <= room` (always clamped by the parent block) with 2-digit stats (`18`/`12`), so an overflow of the third stat box would not have failed it.
3. **Packing & test gaps (`SensorModel.cs`, `sensor.rs`, `SensorTests.cs`, `SensorSelfTest.cs`):**
   - `SensorState.Parse(byte[] b, int length)` did not guard `length > b.Length`.
   - The longer-header forward-compatibility test used an empty payload, never proving the payload is read from offset `header` rather than `61`.
   - Neither native nor C# tests explicitly asserted that aiming at a party actor with nonzero `+0x5a4` / `targetOverkill` shows nothing, and `RenderScan` had no `Allocations.None` steady-frame check.
   - `SensorSelfTest` did not verify moving aim between two monsters or assert `_overkillRow` display visibility.

## Fixes & Commits (on `lane/sensor-overkill`)

1. `1f8c97975` `review(sensor-overkill): hide empty overkill row, tighten Scan stats, guard Parse` — Hides `_overkillRow` when `!hasOverkill`, replaces `showInfo` with `hasOverkill` in `hasMeta` and `_metaKey`, hides `_overkillRow` in `ClearTargetHelp`, gates aiming/Scan overkill on `!sensor.NoOverkill`, adds `white-space: nowrap` and `.scan-stat-last { margin-right: 0; }` (`margin-right: 18px` on `.scan-stat`), guards `length > b.Length` in `SensorState.Parse`, updates `Runtime/UI/README.md`, and extends `SensorTests` + `SensorOverkillLayoutTests` (party/multi-target aims, `length > b.Length`, longer-header payload offset, `NO_OVERKILL` no-empty-box/no-blank-gap, `STR 255 / MAG 255 / OVERKILL 99999` `worldBound.xMax` containment, steady Scan zero-alloc).
2. `5ba26e161` `review(sensor-overkill): add --sensor-cycle and row visibility check to SensorSelfTest` — Asserts `_overkillRow` visibility matches `shownOverkill.Length > 0` in live play and adds `--sensor-cycle` (with `docs/dev-tools.md` note) to step aim to a second fiend, verify its overkill against its kernel record, and assert box width stays unchanged (`sensor-on-2-<look>.png`).
3. `a8ebb2418` `review(sensor-overkill): test party aims and clarify <= 0 overkill rule in sensor.rs` — Short-circuits `read_overkill` on `no_overkill`, clarifies the `<= 0` (`>= threshold`, not `threshold + 1`) rule in the `sensor.rs` header, and adds native assertions that aiming at party slots `0`, `8`, `0x13` with nonzero `+0x5a4` returns `show_info = false` and `target_overkill = 0`.

## Overkill Rule Verification (`upstream/ffx-rust`, read-only)

- **Threshold source:** Kernel monster stat `overkill` (`ffx-kernel/src/schema.rs:545`, record `+0x1c`), copied by `MsSetRamChr` (`ram_monster_data`, `ffx-battle/src/save_param.rs:734`) into actor `+0x5a4` and overkill counter `+0xf60` (battle scripts can also read/write `+0x5a4` via stat `0x10c`, `stat.rs:468` / `stat_set.rs:113`).
- **Per-action reset:** `MsCalcCommand` (`0x007892e0`, `ffx-battle/src/stat.rs:875-876`) resets `target + 0xf60 = target + 0x5a4` for each target of each command immediately before `ms_calc_damage`. Between actions `+0xf60` only holds the previous action's leftover, so showing the threshold (`+0x5a4`) is exact.
- **Comparison (`<=` vs `<`):** `after_damage_process` (`0x0078f060`, `ffx-battle/src/after_damage.rs:933-934`) subtracts each HP damage figure `v` of the action from `+0xf60`. `ms_damage_check_death` (`0x0078c740`, `ffx-battle/src/death.rs:525`) triggers overkill when `mem.read::<i32>(v + 0xf60) <= 0 && NO_OVERKILL.get(mem) == 0` (and `dmg_calc`, `ffx-battle/src/damage.rs:2274`, checks `threshold.wrapping_sub(dealt) <= 0`). Because the check is `<= 0` (`dealt >= threshold`, not `dealt > threshold`), the required damage is **`threshold` verbatim** (not `threshold + 1`). `Overkill 188` matches the game rule exactly.

## Visual Inspection (Implementer + Reviewer Pictures, Both Looks)

- **Implementer's 8 screenshots** (`.scratch/sensor-overkill/{sensor-overkill-box,sensor-off-box,scan-popup-overkill,sensor-scanned-aim-overkill}-{remastered,classic}.png`): `Overkill 188` / `Overkill 924` and Scan `OVERKILL 924` were readable, crisp, and aligned with `Weak:` and the help line; the `388x62 → 388x85` height change sits cleanly above the command menu in the bottom-left with no overlap.
- **Reviewer's fresh screenshots on `x-left` from `7ba93f313` (Remastered & Classic):**
  - **Without Sensor** (`shots/review-{rem-aim2,classic-aim}/sensor-off-{remastered,classic}.png`): Sensor box hidden (`boxVis=False`, `388x62`), no HP or overkill shown.
  - **With Sensor + moving aim between two monsters (`--sensor-cycle`)** (`shots/review-{rem-aim2,classic-aim}/sensor-on-{remastered,classic}.png` and `sensor-on-2-{remastered,classic}.png`):
    - Dingo: `Overkill 188`, `Weak: Fire`, 1-line help, `box=388x85` (`kernel=188`).
    - Water Flan: `Overkill 473`, `Weak: Lightning · Absorb: Water · Half: Fire, Ice`, 2-line help, `box=388x105` (`kernel=473`).
    - Width stays locked at `388` with identical bottom anchoring and zero horizontal jump; `Overkill` tag (`#9fbfb8` / Classic `#c9cde8`) matches `.sensor-cat`, value (`#ffe1aa` / Classic `#fff27a`) matches `.sensor-statuses` and selected HP, and both share the exact left padding of `Weak:` and the help text.
  - **Bosses (including 5-digit thresholds)** (`shots/review-{rem-boss,classic-boss2}/sensor-boss-on-{remastered,classic}.png` Sinspawn Echuilles `Overkill 400`, `box=388x63`; `shots/review-geosgaeno/` Geosgaeno `Overkill 32767`, `box=388x85`; `shots/review-yuyevon/` Yu Yevon `Overkill 99999`, `box=388x63`): clean single-line alignment, zero wrapping or widening.
  - **No overkill line (`overkill == 0` / `NO_OVERKILL` display path)** (`shots/review-nook-{rem,classic}/sensor-nooverkill-on-{remastered,classic}.png`): Dingo with temp `--mods-dir` `stats.overkill=0` (`box=388x64`, `overkill=0`, `line=''`, row `DisplayStyle.None`): `Weak: Fire` sits flush at the top padding with no 20 px blank void in both looks. (`NO_OVERKILL` flag handling itself is verified in native and C# EditMode + Yoga layout tests; in vanilla FFX `NO_OVERKILL` is only set in `testbattle.ebp` / debug menu `0xd1`.)
  - **Scan popup + scanned aim** (`shots/review-{rem-scan,classic-scan2}/sensor-{scan-popup,scanned-aim}-{remastered,classic}.png`): `STR 10  MAG 19  OVERKILL 924` fits cleanly in `.scan-left` with balanced spacing before the column divider in both looks, and post-Scan aiming shows `Overkill 924` (`kernel=924`, `388x105`).

## Checks (at `7ba93f313`)

- `tools/native.sh clippy`: **PASS** (0 warnings).
- `tools/native.sh test linux`: **PASS** (`726 passed, 0 failed, 4 ignored`; `0 game-gated tests skipped`; all 20 `sensor::tests::*` pass).
- `tools/native.sh build linux` & `tools/native.sh install-unity`: **PASS** (installed `libffx_unity_core.so` built at `7ba93f313`; `nm -D` verified `ffxu_battle_sensor`).
- `tools/unity.sh check`: **PASS** (`FFXU compile ok`).
- `tools/unity.sh test EditMode "Sensor|BattleMenu|BattleHud"` (with `FFX_GAME_DIR`): **PASS** (`24/24 passed, 0 failed, 0 skipped`).
- Fresh `tools/unity.sh build linux64`: **PASS** (`Succeeded (0 errors)`, synced to `x-left:/data/shared/ffxu-runs/sensor-overkill-review`).
- Live on `x-left` (0 exceptions in `log-scan`):
  - Aim + `--sensor-cycle` (`6,0,0`): **PASS** Remastered & Classic (`Dingo 188`, `Water Flan 473`, width locked `388`). *(Note: one initial `rem-aim` and one busy-box `classic-scan`/`classic-boss` hit pre-existing `devsave` startup timing on a 96% CPU-busy box; immediate retries passed cleanly with 0 exceptions.)*
  - Scan (`34,0,0`): **PASS** Remastered & Classic (`Larva 924` in popup & post-Scan aim).
  - Boss (`9,1,0` Echuilles, plus `1,0,1` Geosgaeno `32767` and `82,0,8` Yu Yevon `99999`): **PASS** Remastered & Classic.
  - No overkill line (`overkill=0` temp mod): **PASS** Remastered & Classic (`box=388x64`, row hidden).
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/sensor-overkill-review tools/xleft.sh --host x-left sweep 7 15 27`: **3/3 PASS**, 3 exact map/update matches (`7: 9.295`, `15: 6.893`, `27: 6.681`; median/worst `6.893 / 9.295`).
- Cleanup: removed temp mod folder, ran `tools/xleft.sh --host x-left clean --all` (freed 788 MB) and `--host x-boss clean --all`. `git merge-tree --write-tree HEAD ffxu-dev` verified clean zero-conflict merge against current `ffxu-dev` (`3961244ba`).
- Retained untracked evidence in `.scratch/sensor-overkill/`: implementer's `logs/final.log` + PNGs, reviewer's `logs/review*.{log,out}` + `shots/review-*/`.

## Follow-Ups (non-blocking)

1. Expose `ffxu.state.battlers[i].overkill` to Lua mods (gated by the same Sensor/Scan visibility rules as `hp`), noted in `REPORT.md`.
2. Pre-existing `SensorSelfTest.FieldReady` startup stability when `x-left` CPU is saturated (>90%), where `devsave=10`/`52` can occasionally call `RequestBattle` before field init settles.

## Owner Check

Owner check: try in build NNN: in both Remastered and Classic, aim at a fiend without Sensor (no box or overkill line), then with Sensor or Scan on (aiming box above commands shows `Overkill <n>` matching the killing blow damage needed, Scan popup shows `OVERKILL <n>` beside `STR`/`MAG`, moving aim between fiends keeps the box width fixed without jumping, and a boss/5-digit threshold fits cleanly on one line).
