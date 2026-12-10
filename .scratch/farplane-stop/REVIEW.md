review farplane-stop: land with follow-ups
reviewed head 2fe736a5

Independent review of `git diff ffxu-dev...HEAD` (lane head cd8bae3d) after `git merge ffxu-dev` (853e6c87), with
four fix commits. No picture was opened: code, logs and numbers only.

## Findings and fixes (one commit each)

1. **A relaunch inherited the stopped run's environment** (bug; fixed in 4a8b4847).
   `GameHost.StartGame` sets the core's variables in the process environment from the command line
   (`Runtime/GameHost.cs:165-216`; `FFXU_STOP_GAME_AT` from `--stop-game-at` is one). `TryRelaunch`
   (`Runtime/UI/GameStoppedView.cs`) started the new player with `ProcessStartInfo`'s default, which is that
   environment by then. After a `--stop-game-at` run, **Load a save** and **Return to title** started a player
   that stopped again a second after boot, again and again.
   Fix: the host takes the environment once, before its first write (`GameStoppedRules.LaunchEnvironment`), and
   the relaunch hands the new player exactly that. Tests: EditMode `RelaunchEnvironment_IsTheLaunchNotTheProcessNow`
   and `TryRelaunch_HandsTheLauncherTheLaunchEnvironment`; `--selftest-game-stop` fails when the relaunch
   environment has `FFXU_STOP_GAME_AT` (its `relaunch environment:` line: in this process=True, in the relaunch=False).

2. **Return to title was a dead window when the welcome had found the game folder** (bug; fixed in 2fe736a5).
   The relaunch adds `--skip-opening`, which makes the new run a tool run, and `GameHost.Start()` boots a tool
   run only when `--game-dir=` or `FFX_GAME_DIR` names the folder (or it loads a pack or runs a self-test). A
   player started with neither (folder kept by the welcome) relaunches into a window where nothing starts.
   `tools/xleft.sh` always sets `FFX_GAME_DIR`, so no run on a box can show it: found by reading the code.
   Fix: `BuildRelaunchArgs` adds `--game-dir=<the folder this run used>` unless a kept `--game-dir=` or
   `FFX_GAME_DIR` already names one. Test: EditMode `BuildRelaunchArgs_NamesTheGameFolderWhenOnlyTheWelcomeDid`.

3. **The census test ended on an exact count** (brittle across ffx-rust bumps; fixed in d8f61feb).
   `assert_eq!(missing_all.len(), 60)` failed without a reason whenever a pinned ffx-rust ported one of the
   missing targets or called a new address. Now the stub check is the only assertion, wider than before: any
   `mov reg, [imm32]` or `mov eax, [imm32]` followed by `jmp rel32`, at the call target and at every hop of its
   `jmp` chain, whatever the chain ends in. The missing targets are listed on stderr instead of counted.
   Numbers on this head are unchanged: 6055 code targets -> 5807 table, 140 leaf, 48 import_thunk, 60 missing,
   0 stubs. New unit test `global_load_stub_shape_and_registration`.

4. **Docs** (fixed in 8eb7a7ab): `docs/upstream/ffx-prender-scene-thunks.md` was not in the README's list of
   upstream notes; `docs/dev-tools.md` did not describe the stopped screen, `--stop-game-at`,
   `--selftest-game-stop` or `--selftest-farplane`.

## Checked, no change needed

- **Thunks.** `0x00638f50` / `0x00638f80` are entered by a `call` with nothing pushed (`ffx_prender::m5m_b::chain_bit0`
  passes 0 words); they load `ecx` and jump to thiscall methods that take 0 stack words, so `Conv::Cdecl` with
  0 words leaves the same return value and the same stack as the real thunk. A null scene returns 0; the callers
  do not read the scene after the call. `register()` asserts both targets are in the table.
- **Census.** Reads `FFX.exe` with `std::fs::read` and the ported crates' sources, writes nothing, and skips
  with a recorded skip when the game is missing (`test_support::game_dir`).
- **Relaunch.** Strips `--devsave`, `--loadpack*`, `--stop-game-at`, `--selftest*`, `--warp*`, `--pose-*`,
  `--shot*`, `--bench*`, `--ux-shots`, `--world-frame-times`, `--skip-opening`; keeps the rest; adds only the
  pack or `--skip-opening` (and now the folder). No path is built into the code. `Process.Start` runs before
  `Application.Quit(0)`, so the old process exits only after the new one started; a failed start puts its
  message on the page. In the Editor the page refuses in one sentence. Relaunch is the right design for now:
  the host platform installs once per process (`ffx_host::platform::install`), so the core cannot be started
  again in-process without a host reset seam (follow-up 1). Its price is the hand-over of flags and environment,
  which is where bugs 1 and 2 were.
- **While stopped.** Audio detached and held inputs released in `OnGameStopped`; `FfxuKeys.TickBlocked` keeps
  running, so a key held at the stop leaves no stuck edge; the stopped view allocates nothing per frame while
  idle. Every save path goes through `SaveController.Save`, which answers `Saving is unavailable: the game
  stopped.` (F12 Save now, Quick save, the Saves page, the Lua `quick_save`); the self-test checks Save now and
  the warp refusal. Esc twice, F10 open/close and Insert open/cancel: self-test, both looks. F7 was not
  exercised (follow-up 4).
- **Normal runs.** `GameStopped` is a property read; `FFXU_STOP_GAME_AT` unset means no observer work (native);
  the sweep below is exact. My changes add one copy of the environment at game start.
- **Owner save.** `--selftest-farplane` takes `--loadpack=<path>` and ships no path; the copy under `.scratch/`
  is ignored and 26880 bytes; nothing from it is tracked.

## Checks

Before the fixes, on 853e6c87: native clippy ok, build ok, install-unity ok, lib 507 passed / 0 failed / 2
ignored; `tools/unity.sh check` ok; filtered EditMode 101 passed, 0 failed, 0 skipped.

On the reviewed head:
- `tools/native.sh clippy`, `build`, `install-unity`, `test`: clippy ok (13 s), build ok (43 s), install-unity ok. Tests: two full runs and reruns.
  - Run 1: lib 508 passed / 0 failed / 2 ignored (81.4 s, one new test). Cargo then stopped at `ap_share`, failed
    ("ap-share OFF: did not finish battle and results screen", 128.7 s); alone it passed (27.7 s).
  - Run 2 (`--no-fail-fast`, the host at load average 66-85 from another lane's load test): lib 507 passed /
    1 failed (`headless_real_clock_and_besaid_devsave`: asserts 24-36 updates/s, measured 19.0); `ap_share` failed
    again (143.0 s). Every other integration binary passed (battle_cameras, battle_view, char_rename,
    fast_paths_battle_ab 3, fast_paths_census, fast_paths_planted, fast_paths_verify 141.5 s, the small ones).
  - Alone again (load average falling from 13): both ok (64.2 s and 18.5 s).
  Both measure time with the game running and this lane touches neither. Census on this head: 6055 code targets
  -> 5807 table, 140 leaf, 48 import_thunk, 60 missing (now listed), 0 stubs.
- `tools/unity.sh check`: ok (FFXU compile ok, 41 s)
- `tools/unity.sh test EditMode "GameStopped|PauseView|SaveLoad|RoomGraph|SaveGuard|SavesMenu"`: 104 passed, 0 failed, 0 skipped (after fix 1 alone: 103 passed, 0 failed, 0 skipped; the lane had 101)
- `--selftest-game-stop --stop-game-at=4 --devsave=7 --assume-focus` on x-boss (headless, a player built from
  this head): exit 0 in 16 s, log-scan ok, 0 exceptions. Its `relaunch environment:` line reads
  `FFXU_STOP_GAME_AT in this process=True, in the relaunch=False`: the bug of fix 1 was real, and is gone.
- `--selftest-farplane --loadpack=<owner save copy>` on x-left (headless): PASS in 69 s (`control regained on map 257 (story=1138)`, `sawMap257=True, left257=True,
  finalMap=175`), log-scan ok, 0 exceptions. A first attempt failed with "timed out waiting for field control after
  load" because my script handed the run a wrong path (see Run folders).
- `tools/xleft.sh sweep 7 15 27` on x-left: 3/3 PASS, 3/3 exact map/update matches, 3/3 within 12/255: save 7 mean 9.261, save 15
  6.895, save 27 6.681 (the lane: 9.181 / 6.891 / 6.681).

## Owner check (for the list)

The game stopped page (B220): start with `--stop-game-at=5`. After 5 s a full-screen page says
  `The game stopped: stopped on purpose (--stop-game-at=5)` with Load a save, Return to title, Copy report and
  Quit. To check by hand (the self-test covers keyboard only): mouse and pad on the page, both looks (F7);
  F12 > Save now, Quick save and the Saves page answer `Saving is unavailable: the game stopped.`; Esc and
  F10 open and close; Insert opens the bug report; Copy report puts the reason on the clipboard. Return to title
  starts the player again at the title and Load a save in that save: in a player started without a game folder
  on the command line (the welcome found it) the new player must boot, not sit on an empty window. Farplane:
  from the owner's save 210 the entrance scene plays to control and the way South out works.

## Follow-ups

1. In-process restart needs a host reset seam in ffx-rust (the platform installs once per process). Until then a
   relaunch pays the whole boot again.
2. `TryRelaunch` has no latch: two activations in one frame would start two players (`Application.Quit` ends
   the loop after the frame, so it takes exactly that).
3. Census: the call-helper names are a fixed list, so a renamed or new helper in ffx-rust would silently shrink
   the census. `ExeText::load` slices the PE header without bounds checks (a corrupt exe panics, not skips).
4. The stopped screen's self-test does not press F7; the screen's colours are hard-coded in C# (it must work
   while the game-backed Lua is dead), a token pass can follow.
5. Pad: `Tab` and the pad move the cursor down only (wrapping upward); a View press does not switch the help
   line to pad wording.
6. The relaunch skips the welcome: a game folder that moved gives the host's own "set --game-dir= or
   FFX_GAME_DIR" failure line, not the welcome.

7. Two native tests that measure time (`headless_real_clock_and_besaid_devsave`, `ap_share`) fail when the host is
   loaded (load average 66-85 during this review). They should report the load with the failure or wait for a
   quieter host; `tools/native.sh test` stopping at the first failed binary also hides the rest.

Run folders: `tools/xleft.sh clean --all` on x-left (Removed /data/shared/ffxu-runs/farplane-stop-review (448M)) and on x-boss
  (Removed /data/shared/ffxu-runs/farplane-stop-review (249M)); save copies left: x-left 0, x-boss 0. My first
  Farplane script copied the save to a wrong relative path on x-left (the folder name came back with the host
  prefix): that copy and its empty folders were removed at once and checked gone (0 left). Left
  in `.scratch/farplane-stop/review/`: the logs of every check, the helper scripts, `PROGRESS.md`.
