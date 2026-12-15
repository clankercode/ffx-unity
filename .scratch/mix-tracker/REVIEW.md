land with follow-ups
reviewed head 38883290f

Re-merged `ffxu-dev` at `38883290f` after B399 (`368f05101`, Mod API 27); kept both API 27 (`ffxu.places`, `on_fold`) and API 28 (`ModManifest.CurrentApi = 28`, `docs/modding.md` 27 then 28, draggable short-click/L2 folds routed via `_host.ToggleFold`); checks passed: `tools/native.sh clippy` clean, `tools/native.sh test linux -p ffx-unity-core --lib mix` 10/10 passed (0 skipped), `tools/unity.sh check` ok, EditMode expanded filter 382/382 passed (0 failed, 0 skipped).

## Summary

Independent review and fixes for lane B421 (`mix-tracker`, Mod API 28). Merged `ffxu-dev` twice: first (`af1dfb2ea`, resolving `native/ffx-unity-core/src/abi/mod.rs` to keep both `mod mix;` and B418's `pub(crate) mod pause;`) and again (`bb57255ab`) to take `cd69ef34f` (B409's `pc-menu.uss` `-unity-cursor` fix that unblocked `UssStyleSheetTests`). API 28 numbering is preserved (25/26 on `ffxu-dev`, 27 reserved for B399, 28 = B421, 29 = B415).

## Audit against brief & review checklist

1. **Brief met.** Recorded Mixes come strictly from the game's own Mix execution (`MsCheckRikkuLimit` + `MsCommandCueProcess`), not guessed. All item and Mix names are resolved at run time from the game's kernel text (`ffxu.mix.item_name` / `command_name`), with zero game item/Mix names in `tiers.lua`, `main.lua`, or C# tests (two item names found in a Rust test comment in `mix.rs:571-572` were removed in Fix 1). The cheat part (all 64 Mixes, "You can make now" top S/A callout, tier filter) folds and greys in both Esc › Mods (`ffxu.menu.section(..., { cheats = true })`) and inside the tracker window while Settings › Mods › Allow cheat mods is off.
2. **Native hook (`mix.rs`, `abi/mix.rs`, `ffx_unity_mix.h`).**
   - Chains on `MsCheckRikkuLimit` (`0x007a_fbd0`) and `MsCommandCueProcess` (`0x0079_2210`) return the game's `Ret` unmodified, gate on `e.is_main()`, and read `prepare.bin` read-only with `jppc`/`inpc` + live `g_MixTable` refresh fallback.
   - **Findings fixed in `4a5d8ebbd`:**
     - `on_command_cue_process` previously emitted a `MixEvent` whenever `actor + 0x717 != 0`, even when a Mix failed (`targets == 0` in `MsSetRikkuLimit`, where `MsCommandCueProcess` returns `0` and skips `ms_set_save_command`, or `!done` in `MsCommandCueProcess`, where `actor + 0xdf0` stays `2`).
     - Stale/shifted cues were only cleared on `cue + 4 == 0`: if Rikku's cue was deleted (`ms_delete_command_cue`) while another cue sat behind it, slot 1 shifted into `pending.cue` with a different actor ID and non-zero state.
     - `pending.cue` was bounds-checked only to 16 bytes (omitting `cue + 0x10` `targets`), `extract_cue_items` scanned up to 16 slots instead of the 4-slot (`0x48`-byte) cue boundary, `MixTable::from_guest_ram` used `wrapping_add` on `data_off`, `reset()` did not clear `s.table`, and a unit-test comment contained two item names.
3. **Mod API 28 (`ModHost.Api28.cs`, `ModRuntime.cs`, `ModHost.Api2.cs`, `ModUi.cs`, `ModState.cs`, `docs/modding.md`).**
   - `ffxu.mix.catalog()` and `ffxu.mix.pairs_for()` are cheat-gated via `CheatGate(m)`, return read-only tables, charge budgets, and leave API ≤ 27 mods unaffected (`ModManifest.CurrentApi = 28`). Steady battle frames allocate 0 bytes and `mix-tracker` registers zero `update`/`frame` handlers.
   - **Findings fixed in `1a43c33a8` (and visibility helper `229fed80a`):**
     - `ModRuntime.ReadMixInventory` exposed the raw 64-bit FNV-1a hash as `ffxu.mix.inventory().version` (`double`), and `main.lua` formatted it with `string.format("%d", inv_ver)`: every hash `>= 2^63` (50% of hashes) overflowed `long` to `long.MinValue`, causing ~25% of inventory changes to produce an identical signature and skip redrawing the window. Fixed by exposing a monotonic `_mixInvVersion` counter (also bumped on text language change) and using `tostring(inv_ver)` in `main.lua`.
     - `ModRuntime.TurnOff()` did not reset `_lastMixSeq`, and `MixEvents()` did not handle native sequence reset (`seq < _lastMixSeq`), which could drop Mix events after a game restart.
     - `ffxu.mix.item_name`, `command_name`, and `pairs_for` cast Lua numbers directly with `(int)` without rejecting `NaN`, `Infinity`, negative, or out-of-range IDs.
     - Updated stale `API 26` / `0x3084..0x30c3` doc comments in `ModUi.cs`, `ModState.cs`, `ModHost.Api28.cs`, and documented the 256-pair cap for `pairs_for()` in `docs/modding.md`.
4. **WindowDrag.cs, ModWindows.cs, and B409 comparison.**
   - **B409 comparison:** Two separate copies currently exist: B409 (`Runtime/Debug/BugReports.cs:967-1160`) keeps its drag logic private on its modal bug-report layer (using alternating `Translate` structs, normalized `0..1` position, `TrickleDown` + `focusController.IgnoreEvent` to preserve `TextField` caret focus, and a `DragHeld()` mouse-button fallback), while B421 adds the reusable public helper `Runtime/UI/WindowDrag.cs` used by `ModWindows`. They do not clash at compile time or run time. B409 was left untouched in this lane as instructed; a follow-up may optionally share `WindowDrag.Clamp`/`MovedPastThreshold` or keep B409's specialized `TextField`-focus-preserving modal drag separate.
   - **Click-through:** `ModWindows` sets `v.Root.pickingMode = PickingMode.Position` (blocking `ClickToMoveController` and `BattleMenuView.PickBodyAt` via `panel.Pick`) and updates `ModKeys.PointerOverWindow` (blocking `GameInput` mouse presses).
   - **Findings fixed in `36e94a645`:**
     - `ModWindows.ClampDraggedOrHeight` only re-clamped when `layerSize` changed, so a saved `drag_x`/`drag_y` restored before initial Yoga layout (`height == 0`) or a window expanding near the bottom edge was not re-clamped inside the viewport, and `Cards` `ScrollView.style.maxHeight` was not updated on layer resize.
     - `WindowDrag.ApplyTopLeft` did not check `LengthUnit.Pixel`, leaving `Length.Percent(50)` unchanged when dragged to `50px`.
     - `WindowDrag.Controller.OnPointerDown` latched `_pressed` without pointer capture when `canDrag()` was false (affecting non-draggable API 24–27 collapsible windows); hiding a draggable window mid-drag did not release pointer capture; `ModWindows.PointerOver` now stays true while actively dragging.
5. **Default placement (`main.lua`).**
   - **Finding fixed in `1b1c0122a`:** In every default-position implementer still, `x = -224, width = 420` overlapped the CTB bar's active-turn name callout (which extends `RowWidth + 8 + name` ≈ 270–290 px from the safe-area right edge). Adjusted default to `x = -296, width = 412` so it clears both the CTB active-turn name callout on the right and the Mix command list on the left.

## Fixes (test-first commits)

- `af1dfb2ea` — `Merge branch 'ffxu-dev' into lane/mix-tracker` (kept both `mod mix;` and B418's `pub(crate) mod pause;`).
- `4a5d8ebbd` — `lane(mix-tracker): review: guard failed/shifted Mix cues and bounds` (4 new Rust unit tests in `mix.rs` failed first, then passed 10/10 + clippy clean + rebuilt/installed `libffx_unity_core.so`).
- `1a43c33a8` — `lane(mix-tracker): review: fix API 28 bounds, inv version, seq reset` (2 new EditMode tests failed first, then fixed `_mixInvVersion`, `tostring(inv_ver)`, `_lastMixSeq` reset, ID validation, comments/docs).
- `36e94a645` — `lane(mix-tracker): review: fix WindowDrag percent, reclamp, hide capture` (3 new EditMode tests — 2 failed first before fixing `RestoredDragPosReclampsAfterFirstLayoutAndWindowGrowth` store seeding — then fixed `ApplyTopLeft`, `!canDrag()`, `Cancel()` on hide, `ClampedWinSize` + `ScrollView` resize, `PointerOver` during drag).
- `1b1c0122a` — `lane(mix-tracker): review: shift default position left of CTB name` (1 new EditMode geometry test failed first at rightEdge 1040 > 972, then shifted default `x = -296, width = 412`).
- `229fed80a` — `lane(mix-tracker): review: expose NormalizeMixSeq and PointerOverForTest` (public test accessors for `FFXU.Tests`).
- `bb57255ab` — `Merge branch 'ffxu-dev' into lane/mix-tracker` (picked up B409's `cd69ef34f` USS fix).

## Checks

- `tools/native.sh clippy`: **clean** (0 warnings across `ffx-unity-core`, `ffx-import`, `ffx-state-cs`).
- `tools/native.sh test linux`: **passed** (0 failed, 0 game-gated tests skipped; 897 passed across all 3 crates and integration targets, including all 10 `mix` tests).
- `tools/native.sh build linux && tools/native.sh install-unity linux`: **succeeded**; `nm -D` confirmed `ffxu_mix_table`, `ffxu_mix_event_seq`, `ffxu_mix_events`, `ffxu_mix_inventory`, and `ffxu_pause_fade` in the installed plug-in.
- `tools/unity.sh test EditMode "MixTracker|Modding|ModActions|SaveEditor|NativeExports|Overdrive|BattleMenu|BugReportDrag|UssStyleSheet|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`: **356/356 passed, 0 failed, 0 skipped** (including all 16 `MixTrackerTests`).
- `tools/unity.sh check`: **`FFXU compile ok`**.
- `tools/unity.sh build linux64`: **`FFXU build linux64: Succeeded (0 errors)`**.
- `python3 -I tools/check-privacy.py`: **clean** before every commit.

## Live runs & stills

All 4 live runs used developer save 58 (`--devsave=58 --battle=8,0,0 --party=06010500020304ff --mods --assume-focus --selftest-mix-tracker`) on `x-boss` via `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/mix-tracker-review tools/xleft.sh --host x-boss run --headless --timeout 180`:

- **Remastered 1280×720** (`--look=remastered`): exit 0, 0 exceptions; recorded 2 real Mixes (`seq=1, 2`), dragged to `(80, 48)` and persisted across reload.
  - `.scratch/mix-tracker/review-shots/review-remastered-1280-cheats-off.png`: Seen tab shows `v Mix Tracker (2 ready · 2 seen)` with 2 recorded Mix cards sorted by tier (`B` then `C`), live ingredient count chips and `READY` marks; `All Mixes (Cheat off)` tab and `> All 64 Mixes by Tier (Cheat)` section are folded and greyed. Clear gap to the left of the CTB active-turn name callout and clear gap to the right of the Mix item list and help box.
  - `.scratch/mix-tracker/review-shots/review-remastered-1280-cheats-on.png`: All Mixes tab shows `v Mix Tracker · All (46/64 ready)`, `You can make now (top S/A):` with 2 gold `S`-tier craftable cards, `All | S | A | B | C | D | E` tier filter pills, and scrollable 64-Mix list below. Zero overlap with CTB bar, Mix menu, help box, or party HUD.
  - `.scratch/mix-tracker/review-shots/review-remastered-1280-dragged.png`: Window cleanly repositioned top-left at `(80, 48)`, clear of the help box and Mix item list below.
- **Classic 1280×720** (`--look=classic`): exit 0, 0 exceptions; recorded 2 real Mixes (`seq=1, 2`), dragged and persisted across reload.
  - `.scratch/mix-tracker/review-shots/review-classic-1280-cheats-off.png` & `review-classic-1280-cheats-on.png`: Same clean layout under Classic look — Seen tab shows 2 recorded Mixes with cheats folded/greyed; cheats-on shows all 64 Mixes + top S/A callout; clear gap from CTB bar active-turn name callout and clear of the Mix command menu and party HUD.
- **Remastered 2560×1080 (wide)** (`--look=remastered`): exit 0, 0 exceptions; recorded 2 real Mixes (`seq=1, 2`), dragged and persisted across reload.
  - `.scratch/mix-tracker/review-shots/review-remastered-2560-cheats-off.png` & `review-remastered-2560-cheats-on.png`: Wide aspect keeps the Mix Tracker comfortably inset left of the CTB active-turn name callout (`x=1409.17, w=412.50` in panel coords) with ample margin from the Mix menu, help box, and party HUD.
- **Classic 2560×1080 (wide)** (`--look=classic`): exit 0, 0 exceptions; recorded 2 real Mixes (`seq=1, 2`), dragged and persisted across reload.
  - `.scratch/mix-tracker/review-shots/review-classic-2560-cheats-off.png` & `review-classic-2560-cheats-on.png`: Same spotless wide placement and readability under Classic look; zero overlap with CTB bar or command menu.

## Follow-ups

- Optional: share `WindowDrag.Clamp`/`MovedPastThreshold` with B409 (`BugReports.cs`) or keep B409's specialized `TextField`-focus-preserving modal drag separate; optionally add a B409-style `Mouse.current.leftButton.isPressed` release poll to `WindowDrag.Controller` if OS pointer-up outside the window is ever dropped.
- Optional: at extreme compact layouts (`1280×720` at 150% UI scale = `853×480` panel units, where even FFXU's Mix list and Party HUD touch), the user can drag or collapse the Mix Tracker; a future enhancement could auto-compact width/height when `layerSize.x < 960`.
- Optional: synchronize mouse title-bar collapse back into `ffxu.store.collapsed` (e.g. an `on_collapse` callback) so alternating mouse title-bar click and keyboard `O` never requires two `O` presses to resync.

## Cleanup & scratch contents

- Cleaned `x-boss:/data/shared/ffxu-runs/mix-tracker-review` (`301M` removed) and confirmed nothing left on `x-left`.
- `.scratch/mix-tracker/` retains `PROMPT.md`, `REVIEW-PROMPT.md`, `FIRST-LOOK.txt`, `REPORT.md`, `REVIEW.md`, implementer `shots/*.png`, and reviewer `review-shots/*.png`.

## EditMode filter for land batch

`MixTracker|Modding|ModActions|SaveEditor|NativeExports|Overdrive|BattleMenu|BugReportDrag|UssStyleSheet|PrimerHelper|AirshipHelper|BattleInfo|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests`
