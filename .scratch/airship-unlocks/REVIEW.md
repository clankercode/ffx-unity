land
reviewed head a662d6a51

# B355 `airship-unlocks` — Independent Review

## Verdict

`land` — ready after fixing two real bugs found during review (password-screen overlay z-order/clickability and per-frame idle GC allocations in `update`) and extending the live self-test to verify password hit-testing and save+reload persistence.

## Findings & Audit Summary

1. **Save state (verified byte-for-byte against `hiku2100.ebp` and all game event scripts):**
   - Disassembled `hiku2100.ebp` and scanned every event script's `storage=0` variables around `0x0a95` (`SaveData + 0xc81`) and `0x0265` (`SaveData + 0x451`).
   - Only `hiku2100` writes the 9 discoverable bits (`0x07f5`). Search triggers (workers 34..39) write only `v3` (`SaveData + 0xc81`); password branches (`l347`, `l350`, `l353`) write only `v5` (`SaveData + 0x451..0x452`, bits `0x0080`, `0x0100`, `0x0200`) and `v3` (bits 5, 4, 6). No counters, saved list order, achievements, or Cid/Rikku dialogue flags are written.
   - The destination list (`l58..l69`) is rebuilt fresh from `v3` each time `List` opens. Finding a Search spot or entering a password by hand after unlocking it exits cleanly (`(v3 & bit) != 0` skips the Search trigger; `(v5 & bit) != 0` takes the `l348`/`l351`/`l354` already-deciphered branch).
   - Story/superboss bits (1, 3, 11) and visited bits in `v5` are never touched.
   - Save+reload after an unlock (`0x7f5` → save → dev-clear live RAM to `0x000` → Esc › Saves reload) restores `0x7f5` and plays normally.

2. **Gating & dev-only seam (clean):**
   - Refused with a reason when cheat mods are off, `cheats = true` is absent, in battle (`BATTLE`/`BATTLE_PENDING`), during a room change (`JUMP_REQUEST`), in non-password menus, in the sphere grid, or during save/load/merge (`SAVE_MACHINE_STATE` / save screen). Applied on the game thread at the frame boundary (`enqueue_boundary_job`), with one log line and one toast per grant or refusal.
   - `ffxu_dev_clear_airship_destinations` / `DevClearAirshipDestinations` is unreachable from Lua (`IModAirship*` never exposes it) and unreachable from any player menu (called solely by `AirshipHelperSelfTest` under `--selftest-airship-helper`).

3. **Password-screen helper overlay z-order, clickability, and focus (FIXED — commit `189fb838c`):**
   - **Bug found:** While `NameEntry.Open` was true, `Ui.LateUpdate` ran `UiOrder.Settle(NameEntry.Layer)` every frame, pushing `mod-windows-password` behind the full-screen `name-entry-layer` dimmer (`PickingMode.Position`). This visibly dimmed the helper window in `rem-16x9-05-password-screen.png` and swallowed real mouse clicks (previously hidden because the self-test invoked `rt.Host.Click` directly). In addition, `ModWindows.Keys()` still ran while `NameEntry` was open, and clicking the overlay could blur `NameEntryView`'s `TextField`.
   - **Fix:** Preserved `UiOrder.PasswordOverlayLayerName` (`mod-windows-password`) immediately above `name-entry-layer` and below all front layers (Esc menu, saves, toasts) with zero per-frame ping-pong; suppressed `ModWindows.Keys()` whenever `_nameEntryOpen` is true; added `NameEntryView.RestoreFocusAfterOverlayClick()` on overlay clicks/pointer-up (preserving keyboard focus without clobbering gamepad mode).
   - **Test (fail before / pass after):** `ModdingTests.Api17PasswordOverlayStaysAboveNameEntryAndBelowEscMenu` failed before the fix (`mod-windows-password` settled behind `name-entry-layer`) and passes alongside `UiOrderTests` after.

4. **Mod API 17 isolation, read-only tables, budgets/caps, and idle `update` allocations (FIXED — commit `7dddd8796`):**
   - **Bug found:** `airship-helper/main.lua` subscribed to `ffxu.on("update", ...)` and called `ffxu.airship.destinations()`, `ffxu.cheats.allowed()`, and `list_signature()` on every update while idle — allocating 1,558 B/update in EditMode (10 new MoonSharp tables + 10 `ReadOnly` wrappers + Lua string/table churn), plus 12 `UserSettings.Effective()` clones per call in `ModRuntime.EnsureAirshipTextCache()`.
   - **Fix:** Added API 17 event `airship_changed` (gated away from API ≤ 16; fired by `ModRuntime.AirshipEvents` only when discoverable mask, `password_entry`, or `CheatsAllowed` changes), switched `airship-helper` to be purely event-driven (`map_loaded`, `menu_close`, `airship_changed`) with scalar state comparison, cached the read-only `ffxu.airship.destinations()` table per mod until mask or localized text changes, cached constant `ffxu.cheats.allowed()` refusal tuples, and replaced `UserSettings.Effective()` in `EnsureAirshipTextCache()` with a zero-alloc language check.
   - **Tests (fail before / pass after):** `Api17AirshipHelperAllocatesNothingInIdleUpdate` (1,558 B → 0 B per idle update) and `Api17AirshipDestinationsCachesReadOnlyTableUntilStateChanges` (verifying cached reuse, full read-only enforcement on `ffxu.airship`, array, `table.insert`, and entries, and invalidation on mask/text change), plus `Api16ModsDoNotSeeApi17AirshipOrPasswordShow` covering `airship_changed`.

5. **Windows & live self-test coverage (FIXED — commit `a662d6a51`):**
   - Inspected all 10 implementer shots (`rem`/`cls` at 16:9 and 21:9) plus the new post-fix `rev-16x9-05-password-screen.png`: helper sits cleanly in open ocean to the right of the globe on `hiku21` and bright/undimmed beside `Enter Password` with zero overlap or clipping; hides after landing, in battle, in movies, and under the Esc menu.
   - Extended `AirshipHelperSelfTest` to assert live UI Toolkit hit-testing (`ScreenPoint` + `PickedAt` picking `Button` inside `mod-windows-password` above `name-entry-layer`) and to perform a live quick-save after unlocking, dev-clear live flags to `0x000`, reload via Esc › Saves, and verify `0x7f5` returns with playable control.

6. **Privacy (clean):**
   - No game text, destination names, or passwords in tracked files; `python3 -I tools/check-privacy.py` reports `privacy: clean`.

## Fixes Committed

- `a6bbb2146` `lane(airship-unlocks): merge ffxu-dev`
- `189fb838c` `lane(airship-unlocks): keep password overlay clickable above dimmer`
- `7dddd8796` `lane(airship-unlocks): zero per-frame allocs in idle airship helper`
- `a662d6a51` `lane(airship-unlocks): verify password hit-test and save+reload live`

## Checks Run

- `tools/native.sh clippy`: pass (0 warnings).
- `tools/native.sh test linux`: pass (`0 failed`, `0 game-gated tests skipped`; note: an unrelated `msg_skip::tests::voice_hold_holds_eligible_dialogue_window` flaked once under parallel load on the first run and passed cleanly on rerun).
- `tools/native.sh build linux && tools/native.sh install-unity linux`: built and installed at `a662d6a51` (`nm -D` confirmed all 4 `ffxu_*airship*` exports).
- `tools/unity.sh check`: `FFXU compile ok`.
- `tools/unity.sh test EditMode "Modding|Airship|NameEntry|Cheat|BattleInfoTests|HudAnimAvoidanceTests|UiOrderTests"`: `228/228` passed, 0 failed.
- `python3 -I tools/check-privacy.py`: `privacy: clean`.
- Live on `x-left` (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/airship-unlocks-review`, `--devsave=108`, `--selftest-airship-helper=full`, 1280×720 Remastered): `exit 0`, `log-scan: ok` (0 exceptions/errors), verified `0x000 -> 0x004 -> 0x7f5`, cheat-off refusal, password helper `PickedAt` hit-test in `mod-windows-password`, undimmed `rev-16x9-05-password-screen.png`, flight to newly unlocked map `21` (`bsil04`) with helper hidden after landing, and save+reload (`cleared=0x000 reloaded=0x7f5 ctrl=True`).
- Exact sweep (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/airship-unlocks-review tools/xleft.sh --host x-left sweep 7 15 27`):
  - `7`: PASS, `checkpoint matched=True`, `mean=9.263`
  - `15`: PASS, `checkpoint matched=True`, `mean=6.889`
  - `27`: PASS, `checkpoint matched=True`, `mean=6.681`
  - `3/3 self-checks PASS; 3 compared; 3 exact map/update matches; 3/3 within 12/255; median / worst mean RGB difference: 6.889 / 9.263 (0–255).`
- Cleanup: `tools/xleft.sh --host x-left clean --all` (removed 391M) and `tools/xleft.sh --host x-boss clean --all` (nothing left on box); temporary `.scratch/xleft/` logs removed; kept cited `.scratch/airship-unlocks/shots/rev-16x9-05-password-screen.png`.

## Follow-ups

- None blocking landing. (Optional minor UX polish: password destinations `#2`/`#3` currently derive their display name from `macro:macrodic` `11.31` with `" #1"`/`" #2"` suffixes rather than the NavMap Destination List's own label string, which is accurate and localized but slightly differently worded from the in-game list.)

## Owner check

Enable **Airship Helper** in Settings › Mods (and **Allow cheat mods** for unlocks), talk to Cid on the Airship Bridge to open `hiku21`, open **Input** (Enter Password) and click **Show passwords** directly with the mouse on the bright right-hand helper while typing into the password box, then unlock one or all destinations, fly to an unlocked destination, and quick-save/reload to confirm the unlocks persist.
