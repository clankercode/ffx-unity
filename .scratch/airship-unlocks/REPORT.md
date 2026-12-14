ready f97945f1b

# B355 `airship-unlocks` — Report

## What was built

1. **Native (`native/ffx-unity-core/src/cheats.rs`, `native/ffx-unity-core/src/abi/cheats.rs`, `native/include/ffx_unity_cheats.h`):**
   - Read-only `ffxu_airship_destinations(game)` returns the save's live discoverable bitmask (`SaveData + 0xc81 & 0x07f5`), or `-1` when no game is loaded.
   - Frame-boundary cheat `ffxu_unlock_airship_destinations(game, mask)` / `ffxu_unlock_airship_destinations_result(game, ticket, buf, cap)` writes the exact save state the game writes when finding Search or Password destinations, gated by `gate_airship`: refuses unloaded/title, battle/battle_pending, sphere grid, save screen or save machine write/load/merge, room change (`JUMP_REQUEST`), and non-password game menus (allowing the airship password dialog on map `382` where `MENU_ACTIVE_MASK == 0x4000 && MENU_RESERVE == u32::MAX`).
   - Dev-only self-test seam `ffxu_dev_clear_airship_destinations(game)` (not exposed to Lua mods) clears only the 9 discoverable bits so live self-tests on pre-unlocked developer saves (`--devsave=108`) exercise real `0x000 -> 0x004 -> 0x7f5` transitions.

2. **Mod API 17 (`unity/FFXUnity/Assets/FFXU/Runtime/Modding/`, `Interop/FfxGame.Cheats.cs`, `docs/modding.md`):**
   - Read-only `ffxu.airship.destinations()` (no cheat gate required) returning a read-only array of the 9 discoverable destinations (`{ id, bit, name, method, x?, y?, password_num?, password?, found }`), with all localized names and passwords read at run time from `scene:hiku2100` (messages `14..19` and `8..10`) and `macro:macrodic` (`11.128`, `11.31` with `" #1"`/`" #2"`). Zero game names or passwords are stored in git.
   - `ffxu.state.password_entry` and `show = "password"` (`ModShow.Password`, rendered in `_overPassword` via `UiOrder.PlaceUnderFront`) keep helper windows visible and clickable beside FFXU's airship password dialog (`NameEntryView` with `target < 0`) while still hiding on character/aeon rename, Esc/PC menus, movies, maps, developer panels, and save screens.
   - Cheat-gated `ffxu.cheats.unlock_airship(which[, done])` accepting `"all"`, one id (`"search_1"`..`"search_6"`, `"password_1"`..`"password_3"`), one discoverable bit, or an array of them; requires `cheats = true` in `mod.toml` and Settings › Mods › **Allow cheat mods**, with one log line and one toast per grant or refusal.
   - API 16 and earlier mods see none of the API 17 surface.

3. **Bundled Lua mod `airship-helper` (`unity/FFXUnity/Assets/StreamingAssets/mods/airship-helper/`, `api = 17`, `enabled = false`, `cheats = true`):**
   - **Helper (no cheat required):** opens automatically on the airship NavMap (`hiku21`, map `382`) at `top_right` (`area = "safe"`, `y = 76`, `width = 368`) over open ocean to the right of the globe, showing all 9 discoverable destinations with live `[✓]`/`[ ]` found state, Search `X, Y` coordinates, or password hint (`Pw #1..#3`, plus a **Show passwords** toggle and `settings.show_passwords` option).
   - **Beside the airship password screen:** switches cleanly to a compact `width = 256` **Airship Passwords (N/3)** view sitting cleanly to the right of the centered `Enter Password` dialog with zero overlap or text clipping at 16:9 and 21:9.
   - **Esc › Mods:** adds `Airship Helper` (toggle window outside the NavMap, toggle passwords) and `Airship Unlocks (Cheat)` (`Unlock all` plus per-destination Search and Password rows), alongside the in-window **Unlock** and **Unlock all** buttons.

## Save flags and verification

Verified directly by disassembling `hiku2100.ebp` (from `ffx_ps2/ffx/master/jppc/event/obj/hi/hiku2100/hiku2100.ebp`) and locked down by the game-gated native unit test `cheats::tests::hiku2100_script_variables_match_airship_save_offsets`:

- `SaveData` base = `0x0112_ca90`; ATEL storage-0 base = `SaveData + 0x1ec` (`0x0112_cc7c`).
- **`hiku2100` `v3` = `storage0 + 0xa95` = `SaveData + 0xc81` (`u8[2]`, `0x0112_d711`):**
  - 6 Search destinations (workers 34..39 box triggers; display `X = abs(x)`, `Y = abs(z)`):
    - `search_1` (bit 0, `0x0001`): `X 14, Y 60`, map `49` ent `2`, `scene:hiku2100` msg `14`
    - `search_2` (bit 2, `0x0004`): `X 72, Y 36`, map `258` ent `2`, `scene:hiku2100` msg `15`
    - `search_3` (bit 7, `0x0080`): `X 31, Y 75`, map `22` ent `2`, `scene:hiku2100` msg `16`
    - `search_4` (bit 8, `0x0100`): `X 35, Y 58`, map `58` ent `3`, `scene:hiku2100` msg `17`
    - `search_5` (bit 9, `0x0200`): `X 41, Y 59`, map `254` ent `1`, `scene:hiku2100` msg `18`
    - `search_6` (bit 10, `0x0400`): `X 14, Y 43`, map `137` ent `4`, `scene:hiku2100` msg `19`
  - 3 Password destinations (`l347`, `l350`, `l353` in `hiku2100.ebp`) write BOTH `v3` AND **`hiku2100` `v5` = `storage0 + 0x265` = `SaveData + 0x451` (`u8[2]`, `0x0112_cee1`):**
    - `password_1` (bit 5, `0x0020`): `v3[0] |= 32`, `v5[0] |= 128` (`0x0080`), map `92` ent `4`, `macro:macrodic` `11.128`, password msg `8`
    - `password_2` (bit 4, `0x0010`): `v3[0] |= 16`, `v5[1] |= 1` (`0x0100`), map `21` ent `3`, `macro:macrodic` `11.31` + `" #1"`, password msg `9`
    - `password_3` (bit 6, `0x0040`): `v3[0] |= 64`, `v5[1] |= 2` (`0x0200`), map `21` ent `4`, `macro:macrodic` `11.31` + `" #2"`, password msg `10`
- Discoverable mask: `0x07f5`. Story/superboss bits in `v3` (bit 1, bit 3, bit 11) and visited bits in `v5` are never altered.

## Tests (fail before / pass after)

- **Native (TDD):**
  - Before implementation: 5 new `cheats::tests::*airship*` tests failed (`14 passed; 5 failed`).
  - After implementation: `tools/native.sh clippy` passed (0 warnings); `tools/native.sh test linux cheats` passed (`19 passed; 0 failed`, `0 game-gated tests skipped`); full `tools/native.sh test linux` passed (`0 failed`, `0 game-gated tests skipped`).
- **Unity / EditMode (TDD):**
  - Before implementation: `ModdingApi17Tests.cs` failed compile (`CS0246` missing `IModAirship` / `IModAirshipCheats`).
  - After implementation & merge with `ffxu-dev`: `tools/unity.sh check` passed (`FFXU compile ok`); `tools/unity.sh test EditMode "Modding|Airship|NameEntry|Cheat|BattleInfoTests|HudAnimAvoidanceTests"` passed (`217/217`, 0 failed).
- **Privacy:** `python3 -I tools/check-privacy.py` → `privacy: clean`.

## Live checks on `x-left` (`--devsave=108`)

All live runs used developer save `--devsave=108` (`sins00` → Save Sphere Board Airship → `hiku19` → Cid → `hiku21` map `382`) via `tools/xleft.sh --host x-left` with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/airship-unlocks`, 0 exceptions/errors (`log-scan: ok`). Every picture below was visually inspected:

- **Remastered 16:9 (`1280x720`, full flow from dev-cleared `0x000`):**
  - `.scratch/airship-unlocks/shots/rem-16x9-01-navmap-helper.png` — initial `Airship Destinations (0/9)` on `hiku21`, all 9 `[ ]`, unclipped.
  - `.scratch/airship-unlocks/shots/rem-16x9-02-refused.png` — Allow cheat mods OFF refuses with 1 toast, mask unchanged (`0x000`).
  - `.scratch/airship-unlocks/shots/rem-16x9-03-unlocked-one.png` — Unlock selected (`search_2`, bit 2): `0x000 -> 0x004`, title `1/9`, `[✓]` updated, 1 toast.
  - `.scratch/airship-unlocks/shots/rem-16x9-04-unlocked-all.png` — Unlock all: `0x004 -> 0x7f5`, title `9/9`, all 9 `[✓]`, 1 toast.
  - `.scratch/airship-unlocks/shots/rem-16x9-05-password-screen.png` — Airship `Enter Password` open with compact `Airship Passwords (3/3)` beside it, passwords toggled visible, zero overlap or clipping.
  - `.scratch/airship-unlocks/shots/rem-16x9-06-list-unlocked.png` — Game Destination List showing newly unlocked Search and Password destinations alongside the helper window (all passwords unclipped).
  - `.scratch/airship-unlocks/shots/rem-16x9-07-flew-unlocked.png` — Landed on newly unlocked Password destination (`bsil04`, map `21`), helper window closed automatically (`helperHiddenAfterLanding=True`).
- **Remastered 21:9 (`2560x1080`):** `.scratch/airship-unlocks/shots/rem-21x9-01-navmap-helper.png` — crisp, unclipped, open margin to the right of the globe.
- **Classic 16:9 (`1280x720`):** `.scratch/airship-unlocks/shots/cls-16x9-01-navmap-helper.png` — crisp, unclipped.
- **Classic 21:9 (`2560x1080`):** `.scratch/airship-unlocks/shots/cls-21x9-01-navmap-helper.png` — crisp, unclipped.

## Exact sweep (`7 15 27`)

`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/airship-unlocks tools/xleft.sh --host x-left sweep 7 15 27`:
- `7`: PASS, `checkpoint matched=True`, `mean=9.183`
- `15`: PASS, `checkpoint matched=True`, `mean=6.891`
- `27`: PASS, `checkpoint matched=True`, `mean=6.681`
- `3/3 self-checks PASS; 3 compared; 3 exact map/update matches; 3/3 within 12/255; median / worst mean RGB difference: 6.891 / 9.183 (0–255).`

## Scratch & cleanup

- `x-left` cleaned with `tools/xleft.sh --host x-left clean --all` (removed `/data/shared/ffxu-runs/airship-unlocks`, 457M).
- Kept in `.scratch/`: `.scratch/airship-unlocks/shots/` (10 cited PNGs), `.scratch/sweep/` (cited sweep `7 15 27` report/images), and `.scratch/airship-unlocks/REPORT.md`.

## Owner check

Enable **Airship Helper** in Settings › Mods (and **Allow cheat mods** if you want the Unlock buttons), talk to Cid on the Airship Bridge to open the NavMap (`hiku21`), check the right-hand helper window's coordinates/passwords and compact password view beside `Enter Password`, and try unlocking one or all discoverable destinations and flying to one from the Destination List.
