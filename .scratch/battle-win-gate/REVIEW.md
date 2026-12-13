land with follow-ups
reviewed head d5e3673e3 (lane 5b1fb4f5e + report 99e658627, ffxu-dev merged at bf7500f89, review fixes 1093723e7..d5e3673e3)

# B310 battle-win-gate: review (Opus, high)

## Verdict

The gate is real. A release player (`FFXU_RELEASE=1`) cannot force a win:
- **C# side:** the import itself is compiled out. The release `FFXU.Interop.dll` has no `ffxu_request_battle_win`
  string, while the dev DLL has one.
- **Native side:** the game refuses unless the C# side asked for the permission before `ffxu_start`.

Dev builds work as before. The review fixed four issues (below). Each fix has its own commit, and two have a new test.

## Findings

1. **Gate coverage (no change needed).** Every path to a forced win goes through `FfxGame.RequestBattleWin()`. The
   lane's report lists the 15 caller files, and I re-checked them.
   - `NativeMethods` is `internal` to FFXU.Interop.
   - Nothing else writes `END_FORCED`=2. `leave_battle` writes 3 (an escape), and saves only read it.
   - The enemy and kernel editors write data files, not battle state.
   - Lua (`Runtime/Modding`) exposes no win or memory-write call. The lane's IL-scan test enforces that.
   - Release C# can't reach `ffxu_enable_dev_battle_win`: its `DllImport` and the call in `Start` are both under
     `#if !FFXU_RELEASE || UNITY_EDITOR`.
2. **Native flag was process-global and never cleared (fixed, 1093723e7).**
   - Safe in practice: `Game::start` runs once per process (the `BRIDGE` OnceLock), and release C# never enables the
     flag.
   - But the rule "the start after an enable" relied on that. `Game::start` now takes the permission with
     `swap(false)` (SeqCst), so it is fail-closed and one-shot.
   - The latched `Game.dev_battle_win` and the value the dispatcher captured are per game. So a multipart run
     (`--battle-win=N`, B92) still wins every battle.
   - Unit test `dev_battle_win_permission_is_one_shot_and_off_by_default`.
   - Editor domain reload re-attaches through `AttachEditorHandle`. The native game keeps the permission it latched
     at its own start; the editor is dev anyway.
3. **Two definitions of "dev" (fixed, b4feb724c).** `BuildFlavor` and `FfxGame.IsDevBuild` each had their own `#if`.
   - `BuildFlavor.IsRelease` now reads `FfxGame.IsDevBuild`. FFXU.Runtime already references FFXU.Interop.
   - The lane's equality assertion still holds; there is now one source.
4. **A release `--battle-win` was a silent no-op (fixed, 40a2b0e0a).** It now logs
   `ffx battle-win: refused: forced battle wins are for development builds only`. EditMode test
   `BattleWinShortcutLogsARefusalInReleaseBuildsOnly`.
5. **Status self-test re-tap could close its own menu on a slow box (fixed, e59dadfe3).**
   - The lane's new Triangle re-tap fired every 1.5 s while the mask was still 0. A Triangle still queued
     (update-paced taps wait for slow updates) would then shut the menu the first tap opened.
   - The older Confirm re-tap in `OpenMainOption` had the same shape.
   - Both now re-tap only when `GameHost.IsScanTapBusy(scan)` is false.
   - There is no EditMode test (it is coroutine timing). The live Status run covers it.
6. **ABI (no change needed).**
   - Header, Rust and C# signatures match (`void(void)` and `int32_t(ffxu_game*)`). I corrected the header comment
     that said a `void` function was "refused (0)".
   - `NativeExportsTests` reflects over every `DllImport`, so it covers both exports without listing them. It passed
     against the reinstalled plug-in (`nm -D` shows both).
   - An older plug-in without `ffxu_enable_dev_battle_win` fails closed: the `EntryPointNotFoundException` is
     swallowed, nothing gets enabled, and native refuses every request.
   - A plug-in older than B310 also lacks the native gate, but the C# gate still stops release builds.
7. **Status waits (no change needed).**
   - Each stage fails after 5 s without a game update, or after 45 s even while updates tick. Both messages name the
     stage. The run's outer `--timeout` (300 s) is far above either.
   - The boot wait is unchanged (90 s deadline, 120 s boot stall).
   - Only `StatusPageSelfTest` changed. `CheckStageWait` lives in that file, so no other self-test changed.

## Checks (after the review fixes)

- `tools/native.sh clippy`: clean.
- `tools/native.sh test linux`: core 621 passed, 0 failed, 2 ignored. Every other crate and integration test passed.
- `tools/native.sh build linux` and `install-unity linux`: OK, installed at e59dadfe3.
- `tools/unity.sh check`: compile OK.
- `tools/unity.sh test EditMode "BattleWin|BattleUi|StatusPage|StatusOverdrive|Cloister|Multipart|NativeExports"`:
  135/135 passed.
- **Mutations:**
  - Native gate, `check_win_battle_allowed` returning `Ok(())` always: `request_battle_win_refused_unless_dev_enabled`
    FAILED.
  - One-shot fix, `swap` changed to `load`: `dev_battle_win_permission_is_one_shot_and_off_by_default` FAILED ("a
    later start without its own enable is refused").
  - The lane's C# and Status mutations are in its report; I did not repeat them.
- **Live on x-left** (headless, fresh dev player e59dadfe3, `log-scan: ok` on every run):
  - `--devsave=7 --bench=battle --bench-seconds=15 --battle-win --assume-focus`: battle 1 won through `END_FORCED=2`,
    then "ended cleanly"; bench PASS.
  - `--selftest-status-page --devsave=7 --assume-focus`: PASS.
  - `--selftest-party-bars --devsave=15 --party-bars-hurt --assume-focus` (a forced-win self-test): `END_FORCED=2`,
    then PASS.
- **Release-flavoured player** (`FFXU_RELEASE=1`, full build about 6 min, d5e3673e3):
  - Same `--battle-win` bench run as above.
  - Log: `FFXU boot ok (release)`, then `ffx battle-win: refused: ...`.
  - The battle map `/btlmap/cdsp/cdsp00_a/` loaded and the battle bench ran.
  - 0 `END_FORCED` lines; bench PASS.
- Both boxes cleaned (`clean --all`, x-left and x-boss). The release player directory was deleted.

## Follow-ups

1. Other self-tests that copied `OpenMainOption`'s timed re-tap of Confirm or Triangle may have the same slow-box
   double tap. A census of `TapUpdates` callers that re-tap on a timer without `IsScanTapBusy` would settle it.
2. The F12 "Win this battle" button was not clicked live. It goes through the same `RequestBattleWin`, and the gate
   is in that method.
3. No B92 multipart run (Echuilles `9,1,0`) was made. The native permission is per game and is not consumed by a win
   (reasoned above), and PartyBars covered a forced win.
