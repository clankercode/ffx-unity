land with follow-ups
reviewed head e9f2d1268

# Independent Review: B416 `save-editor-1`

Reviewed lane `lane/save-editor-1` (starting from report `04a7d645c`), merged `ffxu-dev` (`ff0271832`), renumbered the
lane from Mod API 25 to **Mod API 26** (keeping API 25 `blitz-scorers-cheat` intact), audited all native/C#/Lua/UI/test
changes against the brief, Owner Notes 1–3, and `upstream/ffx-rust`, fixed all findings, and re-verified native,
EditMode, and live player checks.

## Audit Findings & Fixes

1. **`ffxu-dev` merge & Mod API 26 renumbering (`318f200b8`)**:
   - Kept both sides across `ModHost.Api12.cs`, `ModHost.Api25.cs` (API 25 `blitz-scorers-cheat`), `ModRuntime.cs`,
     `smoke.c` (assigned unique return codes `45`–`47` after `38`–`44`), `ModdingApi24Tests.cs`, and `docs/modding.md`.
   - Moved `save-editor-1` to `ModManifest.CurrentApi = 26`, `ModHost.Api26.cs`, `ModHost.Api16.cs` (`opts.cheats`
     gated on `Api >= 26`), `StreamingAssets/mods/save-editor/mod.toml`, `SaveEditorTests.cs` (API 25 isolation), and
     `docs/modding.md` (`## API version 26`).

2. **Native party slot no-op swap bug & `!queued` last-error contract (`29f0698f6`)**:
   - In `save_editor::apply_party_slot`, moving the last occupied front-line member onto an empty front slot (e.g. sole
     member `[0, 0xff, 0xff]` to slot 1/2, or `[0, 1, 0xff]` member `1` to slot 2) swapped with `0xff` and compacted
     back to the identical lineup while still refreshing the menu, returning `changed = true`, and reporting the
     requested slot instead of the actual compacted slot. Fixed to skip no-op moves, compute `changed` from actual
     before/after diff, and return `chr`'s actual resulting slot.
   - In `abi/save_editor.rs::ffxu_save_editor_apply`, `!queued` closed the ticket without calling
     `g.fail("the game is not running")`, leaving `ffxu_last_error` stale when returning `0`. Fixed to call `g.fail`.
   - Added native unit tests for no-op front-slot moves and `read_section` returning `None` across all `NO_GAME_MAPS`.

3. **Cheats-off lock bypassed by Esc › Mods Filter (`75f2dff2c`)**:
   - `ModActions.Filter` and `ModActions.FilterItems` did not check `section.Locked`, so pressing `Tab` and filtering
     while **Allow cheat mods** was off flattened locked cheat sections (`party`, `ronso-rages`, `omega-minigame`,
     `omega-chests`) into runnable rows (still refused by `CheatGate` on click, but violating the UI fold/grey rule).
   - Added `ModActionGroup.IsSectionLocked` and skipped locked sections in `Filter` / `FilterItems`, with a clear
     cheats-off hint (`ModActions.HasLockedMatch`) when a query matches only locked actions.

4. **Stale UI on same-room/post-battle edits, live callback name, and toast coverage (`ef70d3a66`)**:
   - `save-editor/main.lua` previously refreshed only on load, `map_loaded`, and its own callbacks — missing Lancet
     Ronso Rages learned in battle, in-room chest opens, and same-map save reloads. Added zero-per-frame-cost
     `menu_open` (`kind == "pc"`) and `battle_end` refresh hooks.
   - `ModHost.Api26.cs::AnsweredSaveEditor` copied native's static `name` into the Lua callback table instead of
     `LivePartyName(chr, ...)` (so renamed characters appeared live in toasts but static in callbacks). Fixed.
   - Shortened dynamic party refusal reasons (`"{name} is fixed in the party"`, `"{name} is fixed in that slot"`,
     `"{name} cannot leave during this event"`, `"{name} is not available to join the party"`) and
     `"too many grants are waiting for the game"` in `ModHost.Api12.cs` so no refusal toast truncates.
   - Wired `"Save Editor"`, `"ModHost.Api26.cs"`, and `save_editor.rs` into `ModdingCheatToastTests.cs` so every fixed
     refusal string is continuously measured against the live `PickupFeed` font.

5. **Expanded EditMode tests, live battle refusal check, and docs (`d39013c1b`, `23c47ef4b`, `e97c1a711`, `e9f2d1268`)**:
   - Upgraded `SaveEditorTests` zero-allocation check to `Allocations.None` covering both Mods page **open** and
     **closed** (0 allocations/frame), added Filter-while-cheats-off, all-5-`save_*`-cheats-off + argument validation,
     pre-game fallback + `menu_open("pc")` refresh, and dynamic refusal toast width tests.
   - Updated `SaveEditorSelfTest.cs` to verify live in-battle game-thread refusal (`"not in battle"`) and scroll the
     11th Ronso Rage visibly into `08-battle-kimahri-overdrive.png`.
   - Updated `save-editor/mod.toml` description (mentioning Ronso Rages) and `docs/modding.md` API 26 docs.

## Correctness & Compliance Verification

- **Save offsets & bits verified against `upstream/ffx-rust` and shipped VBF**:
  - Party: `g_PlySave` (`0x0113205c`, stride `0x94`, `+0x2c` bits `0x01`/`0x02`/`0x04`/`0x10`), `IN_PARTY` (`0x011307e8`),
    `OUT_PARTY` (`0x011307eb`), `MsSetSavePlyJoin` (`0x007869b0`), `MsExchangeSaveParty` (`0x00784d00`),
    `TkMenuRefreshPartyList` (`0x008aae10`).
  - Kimahri Ronso Rages: `g_SaveSharedCommands` (`0x011307fc` = `save+0x3d6c`): `0x3068..=0x306f` in `save+0x3d6d`
    (word 0 high byte, bits `0..=7`) and `0x3070..=0x3073` in `save+0x3d6e` (word 1 low byte, bits `0..=3`), pinned
    against `st_number.bin` and `ms_get_save_command`; `g_PlySave[3]` untouched. (Minor doc note: `REPORT.md` prose
    said "word 0" for all 12 bits; the code and tests span word 0 high byte + word 1 low byte accurately.)
  - Omega Ruins chests & flags: all 15 chest workers across 7 save bits (`save+0x03be` bits `0x08..=0x80`, `save+0x03bf`
    bits `0x01..=0x02`) and `v31` (`storage 6 + 0x94`) pinned against shipped `omeg0000.ebp` and `omeg0100.ebp`.
- **Safety gate & sandbox**: refused on title/no game, in battle, game menu/sphere grid open, save/load active, room
  change, cutscene/menu locked (`MENU_ENABLED_GLOBAL` `0x00c5a084` + `CTRL_WORKS` `0x01325ba0` matching
  `AtelGetHyoukaMenuEnable`), and cheats-off (both UI and Lua API). No file/OS access; zero hardcoded Ronso Rage names
  in Rust, C#, or Lua (resolved via `FfxGame.KernelName` with `0x3068..0x3073` fallback before a game loads).
- **UI & toast placement verdict (`01-mod-cheats-off.png`)**:
  - `ModActionsView` sits inside `PauseView` (`ScaledBox`) with `flex-wrap: wrap` on `.pc-mod-btn-row` /
    `.pc-mod-btn-line` and full keyboard/pad/mouse support across 85–150% UI scale and 4:3/16:9/21:9.
  - The `"Key bindings … been re…"` box visible half behind the top-left of the Esc menu in the lane's original
    `01-mod-cheats-off.png` is **not** this lane's bug: it is the game's own `"Key bindings are corrupt. Default key
    bindings have been restored."` system message (`MessageView`, drawn below the Esc menu in `UiOrder`) that appears
    on fresh run folders without FFX's key config (previously noted in `battle-hud` and `capture-helper` reviews).
    Tracked below as a general follow-up.

## Checks & Test Counts

- `tools/native.sh clippy`: **PASS** (0 warnings).
- `tools/native.sh test linux`: **PASS — 891 passed, 0 failed, 4 ignored, 0 game-gated skipped** (including all 12
  `save_editor::tests::*` tests, both real-VBF census tests, and `smoke.c`).
- `tools/native.sh build linux && tools/native.sh install-unity linux`: **PASS** (`nm -D` verified
  `ffxu_save_editor_apply`, `ffxu_save_editor_result`, `ffxu_save_editor_state` exported).
- `tools/unity.sh check`: **PASS** (`FFXU compile ok`).
- `tools/unity.sh test EditMode "SaveEditor|ModActions|Modding|NativeExports|BlitzScorersApi25|UssStyleSheetTests|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`:
  **PASS — 271 passed, 0 failed, 0 skipped** (exit code 0; note `RealDataIsolation` assembly teardown logged
  `InconclusiveException` because a live player session was running concurrently on the host machine and wrote a bug
  report to the real data folder).
- `tools/unity.sh build linux64`: **PASS** (`Succeeded (0 errors)`, build guard clean).
- Live (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/save-editor-review`, `tools/xleft.sh --host x-boss run --headless --timeout 240 -- --selftest-save-editor --minimap=on --devsave=108 --mods --language=en --assume-focus --mute --save-editor-shots=save-editor-shots`):
  **PASS** (`exit 0`, `log-scan: ok: 0 exception/error line(s)`). Verified cheats-off lock/unlock, Ronso Rage `0x3073`
  unlock/lock/re-unlock + save/reload + live battle Overdrive list (`count=11, has 0x3073=True`, highlighted in
  `08-battle-kimahri-overdrive.png`), live in-battle safety gate refusal (`{"error":"not in battle","ok":false}`),
  party remove/rejoin/swap in Triangle menu, and `omeg00` chests `13 -> 10 -> 12 -> 12` persisted across save+reload.
  Refreshed `.scratch/save-editor-1/stills/` with the review run's stills and cleaned
  `/data/shared/ffxu-runs/save-editor-review` (removed 318M).
- `python3 -I tools/check-privacy.py`: **clean**.

## Follow-ups

1. **General UI (not B416)**: hide or dim the game's top-left `"Key bindings are corrupt..."` `MessageView` notice
   behind the Esc menu (or suppress it in fresh isolated test data folders) so it does not poke out behind `PauseView`.
2. **Later save-editor slices (already on BACKLOG)**: party/aeon attributes and aeon join flags (`8..=17`), gear &
   attributes, party items/key items/primers, blitzball, and optional live in-room edits if wanted later.
3. **Minor**: update `save_editor` census test in a future slice to also cross-check the 3 read-only `OMEGA_FLAGS`
   bits (`0x01`, `0x02`, `0x04`) against `omeg0000.ebp` / `omeg0100.ebp` alongside the 15 chest workers.
