ready 4ea8fd245

# Lane B289 `arena-ui` — Monster Arena UI & Shared Capture Reader

## 1. Monster Arena Screen Survey (`nagi07`, map 307, Arena Keeper `n049`, worker 2)

Surveyed read-only `FFX.exe`, all 19 `.swf` movies in `FFX_Data.vbf`, `full_nagi0700.ebp` (worker 2 + `SaveFields.ProgressionFlagsMonsterArenaUnlockQuest` at `ScriptStorage + 0x009f`), `mon_boku.sps2` / `mon_boku_page.sps2`, the 139-entry monster table at `0x00c86708`, and live runs on `x-boss` (`--devsave=82`, warped to map 307).

**Key finding:** None of the 19 `.swf` movies in `FFX_Data.vbf` are Monster Arena screens. Every Monster Arena capture-list, area-select, Area/Species Conquest, Original, and fight-confirmation screen runs inside FFX's `sa_menu` engine under `TkMenuCtrlHelp` (slot `0xb`, `MainMask` bit 11 = `0x800`, `SA_MENU_SBIN == 8`, `mon_boku`). Previously, `FieldMenuView.cs` mapped bit 11 to the one-line `HelpPage` stub (`"Select a menu item to see its help."`), hiding the live `sa_menu` screens completely.

| Screen / Flow | Game Engine Path | Flash (`.swf`)? | Before B289 | After B289 |
|---|---|---|---|---|
| Keeper dialogue & choices (`0x00` intro, `0x03` pre-unlock, `0x0b` unlocked "Now what?") | ATEL script (`full_nagi0700.ebp` w2) → `MessageView` | No | Works (Remastered & Classic) | Works (verified live on `x-boss`, both looks) |
| Weapon shop (Capture weapons, shop `0x2e` = 46) | `TkMenu` slot `0xc` (`MainMask` `0x1000`) → `ShopView` (B102) | No | Works (Remastered & Classic) | Works (verified live: bought Taming Sword `-9,075 Gil`, `gear 91→92`, buy/sell, both looks) |
| Item shop (Distillers & consumables, shop `0x2d` = 45) | `TkMenu` slot `0xd` (`MainMask` `0x2000`) → `ShopView` (B102) | No | Works (Remastered & Classic) | Works (verified live: buy/sell, qty modal, 130% scale, both looks) |
| Pre-unlock capture list (Calm Lands, `mon_boku` pages 18–19) | `TkMenuCtrlHelp` slot `0xb` (`MainMask` `0x800`) → `sa_menu` (`sbin == 8`) | No | **Hidden** by `HelpPage` stub | **Works**: `ArenaPage` FiendList with live `x/10` counts, dimmed `0/10` rows, Prev/Next pager, Exit; both looks |
| Unlocked Area Select (`mon_boku` page 20: 13 areas + Area/Species Conquest + Original) | `TkMenuCtrlHelp` slot `0xb` (`MainMask` `0x800`) → `sa_menu` (`sbin == 8`) | No | **Hidden** by `HelpPage` stub | **Works**: `ArenaPage` 2-column × 8-row Area Select grid, keyboard/pad/mouse (BFS + B85/B29); both looks |
| Per-area Fiend Lists & Creation Lists (`mon_boku` pages 1–17, 21–30) | `TkMenuCtrlHelp` slot `0xb` (`MainMask` `0x800`) → `sa_menu` (`sbin == 8`) | No | **Hidden** by `HelpPage` stub | **Works**: localized game strings, `x/10` counts (`Unlocked`/`Locked` for creations), Gil fees, pager, Back; both looks |
| Fight Confirm Yes/No modal (Fee & Remaining Gil) & "Not caught" / "Not enough Gil" notice modals | `sa_menu` shifted records (`base_x >= 512`, `ML_SLOTS[dxSlot] == -400`) | No | **Hidden** by `HelpPage` stub | **Works**: `ArenaPage` modal card with Fee, Remaining Gil, stacked `GameYesNo` Yes/No or OK; battle launches and deducts Gil |

`ProgressionFlagsMonsterArenaUnlockQuest` (`ScriptStorage + 0x009f`, verified from `full_nagi0700.ebp`): `0x01` = met keeper, `0x02` = accepted Calm Lands capture quest (`0x03` = pre-unlock), `0x08` = completed Calm Lands quest (`0x0b` = unlocked).

## 2. Changes and Tests (each test fails without its change)

### Shared Native Capture-Count Reader (named & documented for sibling lane B291 `capture-helper`)
- **Files:**
  - `native/ffx-unity-core/src/arena_captures.rs`
  - `native/ffx-unity-core/src/abi/arena.rs`
  - `native/include/ffx_unity_arena.h` (included in `native/include/ffx_unity.h`)
  - `unity/FFXUnity/Assets/FFXU/Interop/FfxGame.Arena.cs`
  - `unity/FFXUnity/Assets/FFXU/Runtime/UI/Arena/ArenaCapturesState.cs`
- **What it does:** Reads FFX's 139-entry Monster Arena table (`0x00c86708`, `NkzGetMonsterListNum() = 139`, 104 area fiends + 35 creations), live capture counts via `ffx_battle::save::bridge::ms_get_monster_capture` (`CAPTURES` at `0x01130c9c` = `ScriptStorage + 0x4020`), unlock bits via `ms_get_save_event_flag` (bits 0..3), and `ProgressionFlagsMonsterArenaUnlockQuest` (`0x009f`). Gated on `snap.save.valid` (so B291 never sees `Valid == true` on the title screen), caches pre-encoded `"FXAC"` v1 bytes (1684 bytes), exports `ffxu_arena_captures`, and exposes Rust/C# helpers `find_by_monster_id` / `TryFindByMonsterId`, `TryFindByCaptureIndex`, `area_progress` / `AreaProgress`, and `species_progress` / `SpeciesProgress` (guarding `SpeciesNone = 1000`). Includes strictly `--selftest-arena`-gated `seed_for_self_check` (`ffxu_arena_seed_for_self_check`) for developer-save verification without owner saves.
- **Tests (fail without this change):**
  - `arena_captures::tests::reads_entries_counts_progress_and_encodes_fxac` (fails without table/capture/progress reader & `"FXAC"` encoder)
  - `arena_captures::tests::seed_refuses_outside_self_check_and_sets_flags_inside` (fails without `--selftest-arena` gate or quest/unlock seeding)
  - `abi::arena::tests::abi_rejects_null_and_short_buffers` (fails without null/cap validation in C ABI)
  - `ArenaTests.CapturesWireRoundTripAndProgressQueries` (fails without `"FXAC"` decoder, `TryFindByMonsterId`, `TryFindByCaptureIndex`, `AreaProgress`, `SpeciesProgress`)

### Read-Only `sa_menu` / Monster Arena Observer
- **Files:**
  - `native/ffx-unity-core/src/arena.rs`
  - `native/ffx-unity-core/src/abi/arena.rs` (`ffxu_arena_state`, `"FXAR"` v1)
  - `native/ffx-unity-core/src/lib.rs`, `native/ffx-unity-core/src/abi/mod.rs`, `native/ffx-unity-core/src/game.rs`
- **What it does:** Runs at the update boundary only while `MainMask & 0x800` is set. Evaluates visible records on a private copy-on-write `Overlay` (zero guest-memory writes), sets `ML_IS_TARGET` before `menu_record_condition`, gates all 8 navigation links on `+0x30/+0x32/+0x34` conditions, expands FFX text codes (`sa_msg::expand_codes` + `to::menu_text_code`) and digits (`DIGIT_MODE/VALUE/COLOUR`), resolves monster names read-only via `MONSTER_TEXTS[0..3]` + `excel_data`, separates shifted modal records (`base_x >= 512`), and caches pre-encoded `"FXAR"` bytes.
- **Tests (fail without this change):**
  - `arena::tests::closed_when_help_mask_clear` (fails if observer runs while `MainMask & 0x800 == 0`)
  - `arena::tests::reads_mon_boku_fiend_row_digits_and_dialog_and_encodes_fxar` (fails without record evaluation, `ML_IS_TARGET`, blocked nav-link condition gating, digit/dialog decoding, or `"FXAR"` encoding)
  - `ArenaTests.ArenaStateWireRoundTripAndChangeKey` (fails without `"FXAR"` decoder or change-key hashing)

### Monster Arena UI (`ArenaPage`, `ArenaModel`, `ArenaDriver`, `ffxu-arena.uss`)
- **Files:**
  - `unity/FFXUnity/Assets/FFXU/Runtime/UI/Arena/{ArenaState,ArenaModel,ArenaDriver,ArenaPage}.cs`
  - `unity/FFXUnity/Assets/FFXU/Runtime/UI/Resources/ffxu-arena.uss`
  - `unity/FFXUnity/Assets/FFXU/Runtime/UI/FieldMenuView.cs`
  - `unity/FFXUnity/Assets/FFXU/Tests/EditMode/ArenaTests.cs`
  - `unity/FFXUnity/Assets/FFXU/Runtime/SelfTests/ArenaSelfTest.cs`
  - Docs: `docs/dev-tools.md`, `unity/FFXUnity/Assets/FFXU/Interop/README.md`, `unity/FFXUnity/Assets/FFXU/Runtime/UI/README.md`
- **What it does:**
  - Registers `ArenaPage` on `MainMask` bit 11 in `FieldMenuView` (keeping `HelpPage.cs` intact for existing EditMode tests and providing scrollable generic `sa_menu` fallback for Help / Sphere Monitor).
  - Pure `ArenaModel` classifies Area Select (2-column grid), Fiend List (pre-unlock capture list, per-area fiends, creations), Generic `sa_menu`, and Confirm/Notice modals purely structurally (zero hardcoded game text; every game string comes from live `sa_menu` records via `UiText.Raw`).
  - `ArenaDriver` drives the game exclusively via scan-code taps using BFS shortest paths over live 4-way navigation links, enforcing B85 (first click focuses, second click confirms, hover never sends inputs, cursor-drift abort) and B29 (owned-tap tracking + `host.ClearTap` on close/block/player input, settle + commit-hold anti-bleed).
  - `ArenaPage` styles Remastered (teal glass + B30 `FieldMenuBackdrop`) and Classic (PS2 translucent navy, square borders, yellow highlights), syncing look at the top of `Render()` before the zero-alloc unchanged-wire early return so F7 switches apply immediately even on frames with a new game update.
- **Tests (fail without this change):**
  - `ArenaTests.ModelClassifiesAreaSelectTwoColumns` (fails without 2-column Area Select classification)
  - `ArenaTests.ModelClassifiesFiendListPreUnlockUnlockedAndDialog` (fails without FiendList counts/fees/creations/Confirm/Notice dialog parsing)
  - `ArenaTests.ModelFallsBackToGenericForNonArenaSaMenu` (fails without non-Arena `sa_menu` fallback)
  - `ArenaTests.DriverNavigatesTwoColumnGridAndEnforcesB85AndB29` (fails without BFS navigation, B85 first-click-focus + drift abort, commit-hold, or B29 preemption)
  - `ArenaTests.DriverAnswersDialogWithoutBleeding` (fails without modal Yes/No stepping + confirm)
  - `ArenaTests.ArenaPageRegistersOnBit11AndSwitchesLooks` (fails without bit-11 registration or idle-`Render` `SyncLook()` Classic toggle)
  - `ArenaTests.ArenaPageStagesAreaFiendsAndDialogInBothLooks` (fails without UI Toolkit staging of Area Select, Fiend List, modal dialog, and look classes)

## 3. Checks

- `tools/native.sh clippy`: **PASS** (0 warnings, `Finished dev profile in 9.35s` on `c1e237aa9`; no native changes since)
- `tools/native.sh test` (full): **PASS** (**681 passed, 0 failed**, 0 game-gated tests skipped; includes all 5 Arena native unit tests)
- `tools/native.sh build linux && tools/native.sh install-unity linux`: **PASS** (`nm -D` verified `ffxu_arena_captures`, `ffxu_arena_state`, `ffxu_arena_seed_for_self_check`)
- `tools/unity.sh check`: **PASS** (`FFXU compile ok` on `c1a19c995`)
- `tools/unity.sh test EditMode "Arena|Shop|FlashScreens"`: **PASS** (**23/23 passed** in 5.4 s on `c1a19c995`; `FieldMenuPages|TutorialPages` **32/32 passed**)
- `tools/unity.sh build linux64`: **PASS** (0 errors, `FFXU build guard: no imported level in the build`)
- `python3 -I tools/check-privacy.py`: **PASS** (`privacy: clean`)
- **Live on `x-boss` (`c1a19c995`, `--devsave=82`, 0 exception/error lines in every run):**
  - `--selftest-arena=probe --arena-unlocked=1`: **PASS** (`captures synced unlocked=True area=True species=True orig=True quest=0x0b`; choices `[0]='Chat.' [1]='Fight monsters.' [2]='Buy weapons.' [3]='Buy items.' [4]='Exit.'`)
  - `--selftest-arena=preunlock`: **PASS** (pre-unlock Calm Lands capture list p1/p2: `Skoll 4/10`, `Nebiros 2/10`, 5 dimmed `Unknown 0/10`, Next/Prev paging via mouse driver, clean Exit, Remastered & Classic looks)
  - `--selftest-arena=unlocked`: **PASS** (Area Select 16 cells across 2 columns, Besaid Fiend List `Dingo 3/10 24 Gil` / `Unknown 0/10 18 Gil` / `Water Flan 1/10 27 Gil`, Uncaught Notice modal `"You ain't caught any yet!"`, Fight Confirm Yes/No modal `"Dingo, huh? / You sure about that?"` with Fee `24 Gil` and Remaining `276,106 Gil`, Cancel back to list, Back to Area Select, Area Conquest Creations `Stratoavis — Unlocked — 6,000 Gil` + `Next →`, live training battle launch with Gil `276,130 → 276,106`, Remastered & Classic looks)
  - `--selftest-arena=shops`: **PASS** (Monster Arena Weapon Shop `shopId=46` Capture weapons & Item Shop `shopId=45` Distillers in both looks; also verified live weapon purchase `-9,075 Gil`, `gear 91→92`, sell tab, item qty modal, and 130% UI scale)
- **Sweep on `x-left` (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/arena-ui tools/xleft.sh sweep 7 15 27` on `c1a19c995`):**
  - `7`: **PASS**, `checkpoint matched=True`, `mean=9.222` (19.6 s)
  - `15`: **PASS**, `checkpoint matched=True`, `mean=6.895` (23.6 s)
  - `27`: **PASS**, `checkpoint matched=True`, `mean=6.681` (21.0 s)
  - Summary: **3/3 self-checks PASS; 3 compared; 3 exact map/update matches; 3/3 within 12/255; median / worst mean RGB difference: 6.895 / 9.222 (0–255).**

## 4. Pictures Inspected (all viewed personally via `read_file`)

Every picture below was fetched from `x-boss` and inspected directly (note: visual inspection of the initial Classic shots caught the idle-`Render` `SyncLook()` bug, which was fixed in `c1a19c995` and re-verified on fresh Classic PS2 navy captures):

- Keeper choices (unlocked & pre-unlock):
  - `.scratch/arena-ui/shots/probe/probe-choices-{remastered,classic}.png`
  - `.scratch/arena-ui/shots/preunlock/01-keeper-dialogue-{remastered,classic}.png`
- Pre-unlock Calm Lands capture list (pages 18 & 19, paging & counts):
  - `.scratch/arena-ui/shots/preunlock/02-capture-list-p1-{remastered,classic}.png`
  - `.scratch/arena-ui/shots/preunlock/03-capture-list-p2-{remastered,classic}.png`
- Unlocked Area Select, Besaid Fiend List, Uncaught Notice modal, Fight Confirm Yes/No modal, Area Conquest Creations, and live training battle transition:
  - `.scratch/arena-ui/shots/unlocked/04-area-select-{remastered,classic}.png`
  - `.scratch/arena-ui/shots/unlocked/05-fiend-list-besaid-{remastered,classic}.png`
  - `.scratch/arena-ui/shots/unlocked/06-notice-uncaught-{remastered,classic}.png`
  - `.scratch/arena-ui/shots/unlocked/07-fight-confirm-{remastered,classic}.png`
  - `.scratch/arena-ui/shots/unlocked/08-creations-area-conquest-{remastered,classic}.png`
  - `.scratch/arena-ui/shots/unlocked/09-training-battle.png`
- Monster Arena Weapon Shop (Capture weapons) & Item Shop (Distillers):
  - `.scratch/arena-ui/shots/shops/10-arena-weapon-shop-{remastered,classic}.png`
  - `.scratch/arena-ui/shots/shops/11-arena-item-shop-{remastered,classic}.png`
  - `.scratch/arena-ui/shots/weapon/weapon-buy-{remastered,classic}.png`, `weapon-confirm-modal.png`, `weapon-sell-remastered.png`
  - `.scratch/arena-ui/shots/item/item-buy-{remastered,classic,scale130}.png`, `item-qty-modal.png`, `item-sell-{remastered,classic}.png`

## 5. Cost & Lua Surface Rationale

- **Cost:** Closed (`MainMask & 0x800 == 0`): one mapped `u32` check in native `arena.rs`, one boolean check in `ArenaPage.Render`/`Pump`, zero allocations. Open & idle: `ArenaPage.Render` hashes the raw `"FXAR"` wire bytes (skipping the 4-byte update counter at bytes `8..12`) and skips decode/DOM updates when unchanged (zero managed allocations per frame); native `copy_encoded` reuses `Game.arena` capacity. `arena_captures.rs` skips re-encoding whenever the 139 capture bytes and unlock flags are unchanged.
- **Lua surface:** No new Lua API version is added by B289. B289 implements FFX's own Monster Arena UI (`ArenaPage` on `MainMask` bit 11). The shared native capture reader (`arena_captures.rs`, `ffxu_arena_captures`, `ArenaCapturesState`) is plainly named and documented so sibling lane B291 (`capture-helper`) can expose capture data cleanly without duplicating save-reading code.
- **Cleanup:** Both remote boxes cleaned (`--host x-left clean --all`, `--host x-boss clean --all`). Local untracked `.scratch/arena-ui/{STATE.md,shots/}` kept for the inspected pictures; temporary logs removed.

## 6. Owner Check

Monster Arena UI (B289). Load a real Calm Lands or Airship save where the Monster Arena is unlocked with multiple captured fiends and unlocked Area Conquest, Species Conquest, and Original creations (developer saves only test seeded flags and sample captures, not full real-save progression). Visit the Arena Keeper in the Calm Lands (`nagi07`) and check in both Remastered and Classic looks (F7):

1. Weapon shop (Capture weapons) and Item shop (Distillers) open, buy/sell, and close cleanly.
2. Choosing "Fight monsters." opens Area Select (all 13 Spira areas + Area Conquest, Species Conquest, Original) matching your save's unlocked categories; navigate with keyboard, gamepad, and mouse (first click focuses, second click enters; hover never moves the game cursor).
3. Open several Spira areas and all three Creation categories (Area Conquest, Species Conquest, Original): check that every fiend name, `x/10` count (or `Unlocked`/`Locked` for creations), dimmed `0/10` row, battle fee, and Prev/Next paging matches your save.
4. Confirm an uncaught (`0/10`) fiend: check the notice modal appears and dismisses cleanly.
5. Confirm a caught fiend (or unlocked creation): check the Yes/No modal shows the right Fee and Remaining Gil; cancel once with No/Esc/Back, then confirm Yes to launch a training fight and verify Gil is deducted.
6. Optional: on a pre-unlock save (after accepting the Calm Lands capture quest), choose "Show me the fiends captured so far." and verify the Calm Lands capture counts, Prev/Next paging, and Exit.
