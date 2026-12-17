land with follow-ups
reviewed head 70074f9a5

# B490 devboot-sphere-totals: review

Reviewed ready 47f25a338 (HEAD df40f2ee8) after merging ffxu-dev (7cf94d27a, a docs-only brief), which gave
merge 70074f9a5. The code under review is the same as 47f25a338.

## Findings

1. Correctness: passes.
   - Runs once per dev boot. `devboot::loaded(n)` is set only from the dispatcher's Job::Request reply for an
     Ok DevSave request. `observe` clears PENDING when it serves.
   - In-game loads, new game, room changes and menu reloads never set it, so it never runs for them.
   - No double application. `eiAbmParaGet` rebuilds the totals from scratch: MsInitChrAbilityMap, then the node
     sums, then MsSetSaveParamAll. The call is made once.
   - Order: it is the first frame-job observer, on the frame after the developers' loader copied the block,
     and before the ability curator and the other observers read stats.
   - Bounded wait: in battle (g_BtlStatus/g_BtlExe, the same bytes as ffx-host BTL_STATUS/BTL_EXE) it waits at
     most 600 frames, then gives up with a line. `reset()` in `run_game` drops a stale PENDING.
2. Matches the game's load path: passes.
   - ffx-menu save_load `take_loaded` does COPY_LOADED_SAVE, then ABM_PARA_GET. The lane adds that one missing
     call after `TkDebugLoadViewerSave`.
   - Party, equipment-derived stats and the HP clamp come from MsSetSaveParam inside the same call, as in a
     menu load.
   - Devsave 108 gives Tidus Strength 15 -> 55 and max HP 520 -> 4420, the same as an in-game load.
3. Safety and cost: passes.
   - One FFI call through `Exec::call` with no arguments. Byte reads use fixed addresses through the existing
     reader.
   - Main thread only (`exec.is_main()`).
   - Once it has run, each frame costs one atomic load and allocates nothing. The result String is built once.
4. Self-test (SaveEditorAttributesSelfTest): not weakened.
   - It now picks an ability that is not learned, not a starting ability, not grid-taught, on a page with at
     least one learned ability.
   - It teaches the ability, checks CanForget, forgets it, then teaches it again. The save and reload checks
     are unchanged.
   - It still proves B484's teach and forget rule. A grid-taught ability correctly can't be forgotten once the
     totals are real.
5. Tests: pass.
   - devboot.rs has 5 unit tests on a fixture: boot with the grid, an earlier game's totals, battle wait and
     give-up, nothing waits, refused call.
   - tests/devboot.rs asks for devsave 108 and checks one rebuilt line, stats:0 strength 55 and max_hp 4420,
     no grid ability forgettable, and no second line after 60 updates.
   - Both fail without the call: red commit 955fc24d6. Both are deterministic: a fixed save and a fixed number
     of updates, with no timing.

## Fixes

None needed. No fix commits.

## Checks (on 70074f9a5)

- `cargo clippy`: OK.
- Full native suite (tools/native.sh): 1057 passed, 0 failed, 4 ignored, 0 game-gated skips.
  - devboot unit tests 5/5.
  - `a_developer_saves_boot_reads_the_grid_in_the_stats` OK.
- `tools/native.sh build linux` and `install-unity linux`: OK. The plug-in reports "built at 70074f9a5" and the
  .so contains the new line.
- `tools/unity.sh check`: FFXU compile OK.
- EditMode "SaveEditor|DevSave|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests":
  55/55 passed, 0 failed, 0 skipped (.scratch/unity-EditMode.iDzjlihC.xml).
- `python3 -I tools/check-test-filter.py`: exit 0.
- Player build: Succeeded, 0 errors.
- Live x-boss hidden run `--selftest-save-editor-attributes --devsave=108`: PASS.
  - Rebuilt line: Tidus 15 -> 55, 520 -> 4420.
  - Ability 0x3008 taught, forgotten and taught again.
  - Log scan: 0 errors.
- Release smoke `--selftest-devsave` on devsave 7: PASS (Tidus 15 -> 15, no change).

Logs are in .scratch/devboot-sphere-totals/review/.

## Follow-ups

A. Shadow harness. `SaveLoadCheckpoint.CompareParty`, used only with `--shadow`, compares the save file's maxHp
   and stats with the live party. After the rebuild, live values on saves like 108 differ from the file
   (max HP 4420 live, 4520 in the file). A `--shadow` run on such a save may report party mismatches.
   Devsave 7 is unchanged. Fix: compare after the same rebuild, or skip derived stats.
B. A dev-save request now gives two result lines: the load line and the rebuilt line. Code that drains
   RequestResults expecting one answer per request may take the extra line. For example, RoomWarpSelfTest's
   foreach keeps the last line. Low risk today. Fix: tag the line or send it to the log only.
C. The lane's own follow-ups:
   - Close BACKLOG B484 follow-up 1.
   - Red commit 955fc24d6's message says 4,520. That figure is superseded by 4420.
   - Add `--selftest-save-editor-attributes --devsave=108` to the release.sh smoke set.
