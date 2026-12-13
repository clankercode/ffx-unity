land with follow-ups
reviewed head 804040a8f

# Review of B289 `arena-ui`

Reviewed implementer head `4ea8fd245` (review prompt head `2f3a0a179`), applied review fixes in `0fd6b8d75`, and merged `ffxu-dev` through `d4b181130` (`71c9f5dc9` for B291 `capture-helper` + `NativeExportsTests`, `804040a8f` for B303 `build-waits`).

## Findings & Fixes

1. **Read-only & dev-build gating (`ffxu_arena_seed_for_self_check`)**
   - **Verified read-only:** `arena::read_state<S: Source>(source: &S, update: u32)` and `arena_captures::step` wrap the guest `Arena` in `crate::battle::Overlay::new(source)` where `Source` exposes only `fn read(&self, addr: u32, out: &mut [u8]) -> bool`. Every `Overlay::write_bytes` (`ML_OUT`, `ML_IS_TARGET`, `DIGIT_*`, `SCRATCH_*`) goes exclusively into `Overlay`'s private `HashMap<u32, Box<[u8; 4096]>>` page map and never touches guest memory. Side-effecting / input-polling `SCRIPT_GETTERS` entries (`PadButtonBit6`, `PadButtonBit5`, `PadShoulderHeld`) and unknown getters return `0`.
   - **Gap found & fixed (`0fd6b8d75`):** `ArenaSelfTest.Install()` did not check `BuildFlavor.IsDev`, and `FfxGame.SelfCheckSeedArena` did not compile out `ffxu_arena_seed_for_self_check` under `FFXU_RELEASE`. A release build launched with `--selftest-arena` could therefore still invoke the seeder.
     - Fixed in `unity/FFXUnity/Assets/FFXU/Runtime/SelfTests/ArenaSelfTest.cs` (`if (!BuildFlavor.IsDev) return;`) and `unity/FFXUnity/Assets/FFXU/Interop/FfxGame.Arena.cs` (`#if FFXU_RELEASE && !UNITY_EDITOR` compiles out the `[DllImport]` and returns `false`).
     - Native `game.rs` double-checks `arena_captures::self_check_running(std::env::args_os())` at both enqueue and dispatch; `seed_for_self_check` refuses when `!self_check`. Zero references exist in `Runtime/Modding/` (unreachable from mods or Lua). Added arg-matching tests for `self_check_running` in `arena_captures::tests`.

2. **Shared `MainMask` bit 11 (`TkMenuCtrlHelp`, `sa_menu`)**
   - **All `SA_MENU_SBIN` screens** (from `upstream/ffx-rust/crates/ffx-sg/src/state.rs` `SA_MENU_FILES` and `g_HelpSps2Files` at `0x00c58e44`):
     - `2`: `test_proj` (PS2 debug/test menu)
     - `5`: `now_help` (Triangle › Help)
     - `8`: `mon_boku` (Monster Arena: pre-unlock capture list, Area Select, Fiend/Creation lists, fight confirm & notice modals)
     - `11` (`0xb`): `s_monitor` (Sphere Monitor / Luca Theater)
     - `14` (`0xe`): `dvdcopy` (PS2 HDD copy utility)
   - **Gaps found & fixed (`0fd6b8d75`):**
     - `_pager` (`← Previous` / `Next →`) lived inside `_fiendPane`, which is hidden on `ArenaScreenKind.Generic`, so multi-page non-arena `sa_menu` screens could never show pager buttons even though `ArenaModel.BuildGeneric` set `HasPrevPage`/`HasNextPage`. Moved `_pager` into `_body` and enabled it for `showFiends || showGeneric`.
     - Bumped `MaxGenericSlots` from `32` to `64` (pre-allocated once, 0 B/frame) so dense Help / Sphere Monitor pages do not truncate.
     - Added `"Sphere Monitor"` fallback title when `Sbin == 11` and `.arena-generic-dimmed` styling.
     - Added `--selftest-arena=help` and verified Triangle › Help (`sbin == 5`, 155 pages) live in both looks: displays `"Information on basic terms."`, focusable `Basic Terms` / `Reference`, footer hints, and `Back`, far better than the old one-line `HelpPage` stub.

3. **Driver, B85, B29, and stuck-tap prevention**
   - **Verified:** All input goes strictly through `host.TapUpdates(scan)` along BFS shortest paths over live 4-way navigation links (`Nav[0..4]`). Hover is CSS `:hover` only (zero pointer-enter/move handlers). B85 holds: first click focuses without confirming, second click confirms with cursor-drift abort (`state.TargetRec != _targetRec`) and `CommitHoldSeconds` (1.0 s) + `SettleUpdates` (5 updates) anti-bleed.
   - **Gaps found & fixed (`0fd6b8d75`):**
     - `ArenaPage.Pump` did not include `!host.Focused` in `blocked`. On window focus loss, `GameHost.SetFocused(false)` clears active taps in `GameInput`, but an in-flight multi-step `ArenaDriver` goal could keep queueing `host.TapUpdates` while unfocused. Fixed via `bool effBlocked = blocked || !host.Focused;`.
     - `playerActed` previously cleared only `TapMaskNav`, leaving owned `Confirm`/`Cancel` synthetic taps uncleared if the player acted right after clicking. Fixed to clear `TapMaskAll` (`GameInput.ClearTap` only clears synthetic taps, never physical keys).
   - **Verified no stuck tap:** Esc (`Pause.Blocking`), focus loss (`!host.Focused`), battle start (`World.Battle` -> `!IsMaskUp` + `Show(false)`), room change (`World.MapChange` -> `!IsMaskUp` + `Show(false)`), and F7 (look sync only). Added `MaskUpClearsOnBattleRoomChangeEscAndBitClear`.

4. **Duplicate capture reader comparison (B289 `arena_captures.rs` vs B291 `capture.rs`)**
   - **Offsets & layout (exact match):** Both read the 139-entry (`0x8b`, `NkzGetMonsterListNum`) × 8-byte table at `0x00c8_6708` (`+0 u16 monster_id`, `+2 u16 species_id`, `+4 u16 area_id`) and live capture counts from `ffx_battle::save::bridge::CAPTURES` (`0x0113_0c9c` = `ScriptStorage + 0x4020`). B289 also reads `monster_id`, arena unlock bits (`ms_get_save_event_flag` bits `0..3`), and `ProgressionFlagsMonsterArenaUnlockQuest` (`ScriptStorage + 0x009f`); B291 additionally reads battle/party Capture-weapon state (`BATTLE_PARTY`/`IN_PARTY`, `PLY_SAVE + 0x2d`, `EQUIPMENT + 0x0e..+0x16` for `0x807a`) and enemy arena indices (`actor + 0x6d6`).
   - **Disagreement 1 — Clamping counts > 10:** `ms_get_monster_capture` returns the raw `u8` (`AddMonsterCapture` clamps writes to `CAPTURE_MAX = 10`). B291 clamped reads with `.min(10)`; B289 did not. **Fixed in B289 (`0fd6b8d75`):** `read_capture_count` now clamps to `MAX_CAPTURES` (10), tested with `200 -> 10`.
   - **Disagreement 2 — Valid-save gating:** B289's observer gates on `snap.save.valid` + `is_mapped(MONSTER_LIST_ADDR, 2)` + `first_id != 0`, so title-screen reads never report `Valid == true`. B291's `capture::read` checks only `!any_area` (and `ffxu_capture_record` does not check `snap.save.valid`), so it can report `valid = 1` on the title screen once the image is mapped. B289's direct `read_all` also set `FLAG_VALID` unconditionally on empty memory. **Fixed in B289 (`0fd6b8d75`):** `read_table_and_captures` returns `false` and zeroes `out` when the table is unmapped/all-zero, `read_all` sets `FLAG_VALID` only when populated, and doc comments note live callers must gate on `snap.save.valid` / `is_valid()`.
   - **Disagreement 3 — At-least-once (1) vs 10 rule & `SPECIES_NONE`:** B291 hardcoded `>= 1` (FFX's Area Conquest rule `AtelCheckCaptMonster(1, area_id, 1)`). B289's `area_progress(entries, area_id, min_count)` supports both `1` and `10`. **Fixed in B289 (`0fd6b8d75`):** Rust `species_progress` previously missed the `SPECIES_NONE` (`1000`) guard that C# had, and neither guarded `0`. Added `area_conquest_progress` (1+ rule) in Rust & C#, guarded `0` and `SPECIES_NONE`, exported `pub mod arena_captures;` in `lib.rs`, and added the allocation-free `read_table_and_captures(mem, &mut [ArenaMonsterEntry; 139]) -> bool` so B291 can switch directly to B289's reader.

5. **Cost & leaks**
   - **Closed:** Native `arena::observe` reads 4 bytes from `MENU_MAIN_MASK` and uses a read-only `OPEN.load(Ordering::Acquire)` before any swap (`0fd6b8d75`); C# checks bit 11 in `FieldMenuView.Section` and 3 booleans in `ArenaPage.Pump`.
   - **Open & idle:** Measured **0 bytes/frame** across 50 idle frames (with advancing `Update` counter) via `AllocCounter` in `ArenaTests.OpenIdleWireRenderAllocatesZeroBytesAndTwentyOpenCloseCyclesDoNotLeak`.
   - **20× open/close:** Verified exact `VisualElement` subtree node count unchanged across 20 open/stage/close cycles alternating Area Select and Fiend List + Confirm Dialog; all buffers and UI slots are pre-allocated and reused.

6. **Mutation checks**
   - **Native mutation:** Disabled nav-link condition gating in `arena.rs` (`(r != 0) != invert` -> `true`). `tools/native.sh test linux -p ffx-unity-core --lib arena` failed `arena::tests::reads_mon_boku_fiend_row_digits_and_dialog_and_encodes_fxar` (`assertion left == right failed: left: -2, right: -1`). Reverted.
   - **C# mutation:** Disabled B85 cursor-drift abort in `ArenaDriver.cs` (`ConfirmItem`). `tools/unity.sh test EditMode "ArenaTests.DriverNavigatesTwoColumnGridAndEnforcesB85AndB29"` failed (`Expected: 0, But was: 28` = `ScanConfirm`). Reverted.

## Fixes Committed

- `0fd6b8d75` `review(arena-ui): dev-gate seeder, share capture reader, fix focus & pager`
- `71c9f5dc9` `Merge branch 'ffxu-dev' into lane/arena-ui` (resolved `Job` enum conflict in `native/ffx-unity-core/src/game.rs`, keeping both `SeedArena` and `Capture`)
- `804040a8f` `Merge branch 'ffxu-dev' into lane/arena-ui` (clean merge of B303 `build-waits`)

## Checks

### On `0fd6b8d75`
- `tools/native.sh clippy`: **PASS** (0 warnings)
- `tools/native.sh test`: **PASS** (**683 passed, 0 failed, 4 ignored**, 0 game-gated tests skipped)
- `tools/native.sh build linux && tools/native.sh install-unity linux`: **PASS** (`nm -D` confirmed `ffxu_arena_captures`, `ffxu_arena_seed_for_self_check`, `ffxu_arena_state`)
- `tools/unity.sh check`: **PASS** (`FFXU compile ok`)
- `tools/unity.sh test EditMode "Arena|Shop|FlashScreens|FieldMenuPages|TutorialPages|HelpPage"`: **PASS** (**58/58 passed** in 4.94 s, including all 12 `ArenaTests`)
- `tools/unity.sh build linux64`: **PASS** (`FFXU build guard: no imported level in the build`, 0 errors)
- **Live on `x-boss` (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/arena-ui-review`, synced `0fd6b8d75`, 0 exception/error lines in all runs; every picture inspected via `read_file`):**
  - `--selftest-arena=unlocked --devsave=82 --assume-focus`: **PASS** (32 s, `captures synced unlocked=True area=True species=True orig=True quest=0x0b`, Area Select 16 cells, Besaid Fiend List, Uncaught Notice modal, Fight Confirm Yes/No modal, Area Conquest creations, live training battle launch `gil 276130 -> 276106`; both looks inspected in `.scratch/arena-ui/review-shots/shots-unlocked/`).
  - `--selftest-arena=preunlock --devsave=82 --assume-focus`: **PASS** (24 s, `captures synced unlocked=False quest=0x03`, pre-unlock Calm Lands capture list p1/p2 `Skoll 4/10`, `Nebiros 2/10`, Prev/Next paging, clean Exit; both looks inspected in `.scratch/arena-ui/review-shots/shots-preunlock/`).
  - `--selftest-arena=help --devsave=82 --assume-focus`: **PASS** (20 s, Triangle › Help `sbin=5 page=0/155 kind=Generic title='Information on basic terms.'`, `Basic Terms` / `Reference`, clean close; both looks inspected in `.scratch/arena-ui/review-shots/shots-help/`).
- **Sweep on `x-left` (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/arena-ui-review tools/xleft.sh sweep 7 15 27`, synced `0fd6b8d75`):**
  - `7`: **PASS**, `checkpoint matched=True`, `mean=9.224` (20.6 s)
  - `15`: **PASS**, `checkpoint matched=True`, `mean=6.888` (23.1 s)
  - `27`: **PASS**, `checkpoint matched=True`, `mean=6.681` (21.8 s)
  - **3/3 PASS; 3 exact map/update matches; 3/3 within 12/255; median / worst mean RGB diff 6.888 / 9.224.**
- **Boxes cleaned:** `--host x-left clean --all` (removed 293M), `--host x-boss clean --all` (removed 290M).

### Post-merge on `71c9f5dc9` / `804040a8f`
- `tools/native.sh clippy` (on `71c9f5dc9` and re-run on `804040a8f`): **PASS** (0 warnings, 8.47 s)
- `tools/native.sh test linux -p ffx-unity-core --lib arena` (on `71c9f5dc9`): **PASS** (7/7 passed)
- `tools/native.sh test linux -p ffx-unity-core --lib capture::tests` (on `71c9f5dc9`): **PASS** (5/5 passed)
- `tools/native.sh build linux && tools/native.sh install-unity linux` (on `71c9f5dc9`; no Rust lib changes in `804040a8f`): **PASS** (`nm -D` verified `ffxu_arena_captures`, `ffxu_arena_seed_for_self_check`, `ffxu_arena_state`, `ffxu_capture_record`)
- `tools/unity.sh check` (on `804040a8f`): **PASS** (`FFXU compile ok`)
- `tools/unity.sh test EditMode "Arena|Shop|FlashScreens|FieldMenuPages|TutorialPages|HelpPage|NativeExports"` (on `804040a8f`): **PASS** (**61/61 passed, 0 failed, 0 skipped** in 6.39 s, including `NativeExportsTests.TheInstalledPluginExportsEveryImportedEntryPoint`)

## Follow-ups

- **Consolidate B291 `capture.rs` onto B289's `arena_captures`:** B291 landed in `ffxu-dev` (`e0fe98e15`) during this review with its own `capture.rs`. Follow up by switching `capture.rs` to call `crate::arena_captures::read_table_and_captures` and gating `ffxu_capture_record` on `snap.save.valid` / `crate::arena_captures::is_valid()`.
- **Sphere Monitor (`SA_MENU_SBIN == 11`) live check:** Verified structurally in EditMode (`GenericSaMenuShowsPagerAndSphereMonitorFallbackTitle`) and live via sibling non-arena `sa_menu` screen Triangle › Help (`sbin == 5`); Luca Theater Sphere Monitor (`sbin == 11`) can be checked on a Luca save with purchased spheres.

## Owner Check

Monster Arena UI & shared `sa_menu` (B289). Load a real Calm Lands or Airship save with unlocked Monster Arena captures and creations, and check in both Remastered and Classic looks (F7):

1. Open Triangle › **Help** first (shared bit 11, `sbin == 5`): verify help text renders cleanly, navigates/pages if applicable, and closes cleanly back to the Triangle menu without affecting any other page.
2. Visit the Arena Keeper in the Calm Lands (`nagi07`): verify Weapon Shop (Capture weapons) and Item Shop (Distillers) still open, buy/sell, and close cleanly.
3. Choose **"Fight monsters."** to open Area Select (13 Spira areas + Area Conquest, Species Conquest, Original): verify keyboard, gamepad, and mouse controls (first click focuses, second click confirms, hover never moves the cursor).
4. Enter several Spira areas and Area/Species Conquest and Original creation lists: verify fiend names, `x/10` counts (or `Unlocked`/`Locked`), dimmed `0/10` rows, battle fees, and Prev/Next paging match your save.
5. Confirm an uncaught (`0/10`) fiend to verify the notice modal dismisses cleanly; confirm a caught fiend to verify the Fee & Remaining Gil Yes/No modal, cancel once, then confirm Yes to launch a training fight and verify Gil is deducted with no stuck inputs.
6. Test Esc pause, F7 look toggle, and alt-tabbing (focus loss) while navigating the Arena menu: confirm no stuck taps or delayed clicks occur on return.
