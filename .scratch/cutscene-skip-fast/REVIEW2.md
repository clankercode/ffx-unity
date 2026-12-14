land
reviewed head 10f6db4c4

## Summary

Second review and closing fixes for lane B344 (`cutscene-skip-fast`, owner reports 1010 + 1542). Merged `ffxu-dev` (`1b58004f0`), re-reviewed `70f955fa0`'s fixes and the native pacer against every player-decision screen, fixed all open findings from the first review (4-7) plus two gaps caught during re-review and live testing.

## Re-review of 70f955fa0 and new findings

- **70f955fa0 verified OK (with hardening below)**: title/boot (`0x17`, `0x15c`) and Blitzball match (`62`) map blocks, `msg_skip::reset` clearing `CUTSCENE_SKIP_ACTIVE`, `CancelSkip` clearing native active even when `!game.IsRunning`, and the skip generation counter isolating per-skip press counts across same-update restarts.
- **Finding R1 (medium, fixed in `427950eb2`)**: `cutscene_skip.rs` lacked native refusal checks for save screens (`g_SaveMachineState` `1..=6 | 0xb..=0x11 | 0x15..=0x1b`, `g_SaveScreenState != 0`), movie playback (`g_MessageWindowMode == 1`, `g_FMVPlayerManager +0x6d0 != 0`), the Triangle menu open word (`0x025d_16c0 != 0`), dummy controller demos (`0x0186_a430 != 0`), and `TO_MSG_WINDOWS` selection words (`+0x1c`/`+0x1e`). Shops (`0x1000`/`0x2000`), name entry (`0x4000`), sphere grid (`0x80000`), and tutorials (`0x400000`) are blocked via `MENU_MAIN_MASK`, and battles via `BTL_STATUS`/`BATTLE_PENDING`. Additionally, `CHOICE_SEEN` was overwritten with `false` on subsequent updates, `held_key()` did not gate on `cutscene_skip_active()` / `!UI_HOLD` (leaving a race window after cancel or UI hold), `started()` did not clear a stale `UI_HOLD` left by a prior `StopReason.Ui`, and `PauseView.Dispose` bypassed `CancelSkip`.
- **Finding R2 (medium, caught live while closing Finding 4; fixed in `1358a34f0`)**: Multi-page (`{01}`) unvoiced dialogue windows (e.g., Calm Lands `nagi00` workers 11, 13, 14) leave `g_AtelMsgWindows +0x1d` `mode == 0` until the last page finishes crawling (`Native_MsgWait` sets `0x10` only then), and single-page unvoiced lines also keep `mode == 0` while crawling. Requiring `mode & 0x10 != 0` caused the pacer to stall forever with 0 presses on page 1 of multi-page unvoiced dialogues and to wait out the full classic crawl despite `msg_skip` waiving the lock. Fixed to also advance eligible unvoiced field dialogue windows (`type & 0x1000 != 0`, `& 0x0400 == 0`, `flags & 0xf == 0`, `in_use == 1`, `auto_12 == 0`, rebased `TO_FUNC_PAD_MESSAGE_NORMAL`, `st2e` in `1..=3`, `!voice_active`), leaving voiced lines (`0x2002`) and auto-advance captions untouched.

## Open findings from first review (all fixed)

- **Finding 4 (live dialogue-heavy proof)**: Verified live on Calm Lands `devsave=82` (`nagi00`) multi-page unvoiced dialogues via `--skip-talk` (`10f6db4c4`):
  - Worker 11 (4 `{01}` pages, Al Bhed messenger): before `1358a34f0` stalled with 0 presses; natural x1 `3.47 s` (6 manual taps), natural x8 `2.58 s` (5 taps) -> skip x16 + native pacer **`1.00 s`** total to control (**`6` native pacer presses**, all 4 pages cleared between updates 89 and 104 while C# saw `untappable=True` / `mode=0`, proving the pacer itself advanced every page; speed back `1.5`).
  - Worker 14 (3 `{01}` pages): before `1358a34f0` stalled with 0 presses; natural x1 `2.34 s` (4 manual taps) -> skip x16 + native pacer **`1.13 s`** total to control (**`4` native pacer presses**, updates 89 to 101; speed back `1.5`).
- **Finding 5 (speed-restore tests)**: Added `SpeedRestoresAcrossEveryStopReasonAndExitPath`, `HandPickedSkipSpeedStaysAcrossEveryStopReason`, and `NativePacerRestartSuppressesCSharpTapsWhilePressesAdvanceAndResetsCount` in `CutsceneSkipTests.cs` (`68208ca2f`), covering every speed in `UserSettings.Speeds` across finish (`Control`), chord/Esc cancel, button click, snapshot/number/native choice, battle, mid-cutscene and blocked-map room changes, game stop, Esc/FFXU UI/menus/name entry/pause/movie/stall/tutorial end, focus loss, hand-picked x16 across all stop reasons, and native-pacer restart.
- **Finding 6 (rebase pad handler addresses)**: Rebased `TO_FUNC_PAD_MESSAGE_SELECT` and `TO_FUNC_PAD_MESSAGE_INPUT_VALUE` (and `TO_FUNC_PAD_MESSAGE_NORMAL` in `1358a34f0`) via `ImageBase::rebase` backed by `ArenaRef::image_base` (`e20482e76`), with a shifted-base fail-before test.
- **Finding 7 (same-frame click + chord)**: Tracked `_buttonStartFrame` in `CutsceneSkip.OnChord` (passed `Time.frameCount` from `PauseView`) so a Skip cutscene click and `Ctrl+Shift+Right` in the same frame never cancel each other in either order, while a chord on the next frame cancels normally (`61c77ce9c`), with fail-before test `ButtonClickAndChordInSameFrameDoNotCancelEachOther`.

## Commits

- `1b58004f0` Merge branch `ffxu-dev` into `lane/cutscene-skip-fast`
- `427950eb2` `lane(cutscene-skip-fast): harden native pacer refusals and stop/UI-hold` (fail-before Rust tests)
- `e20482e76` `lane(cutscene-skip-fast): rebase pad handler addresses against image base` (fail-before Rust test)
- `61c77ce9c` `lane(cutscene-skip-fast): prevent same-frame click and chord from cancelling` (fail-before EditMode test)
- `68208ca2f` `lane(cutscene-skip-fast): add speed-restore and restart EditMode tests`
- `1358a34f0` `lane(cutscene-skip-fast): advance crawling and multi-page unvoiced lines` (fail-before Rust test)
- `10f6db4c4` `lane(cutscene-skip-fast): add --skip-talk=W to CutsceneSkipSelfTest`

## Checks (at `10f6db4c4`)

- `tools/native.sh clippy`: clean (`-D warnings`).
- `tools/native.sh test linux`: **785 passed, 0 failed, 4 ignored**, 0 game-gated tests skipped (13/13 in `cutscene_skip::tests`).
- `tools/native.sh build linux` + `tools/native.sh install-unity linux`: built and installed; `nm -D` confirmed all 4 `cutscene_skip` exports (`ffxu_cutscene_skip_choice_seen`, `ffxu_cutscene_skip_presses`, `ffxu_set_cutscene_skip_active`, `ffxu_set_cutscene_skip_ui_hold`).
- `tools/unity.sh check`: `FFXU compile ok`.
- `tools/unity.sh test EditMode "Skip|Cutscene|Movie"`: **413 passed, 0 failed, 1 skipped** (414 total).
- `tools/unity.sh build linux64`: `FFXU build linux64: Succeeded (0 errors)`.
- Live runs (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/cutscene-skip-review`, headless on `x-boss` while `x-left`'s GPU tmc slots 40-49 were full; all `log-scan: ok`, 0 errors):
  - Multi-page unvoiced dialogue (`devsave=82`, `--skip-talk=11`): natural x1 `3.47s` (6 taps), natural x8 `2.58s` (5 taps) -> skip x16 **`1.00s` (`taps=6`, PASS, speed back `1.5`)**.
  - Multi-page unvoiced dialogue (`devsave=82`, `--skip-talk=14`): natural x1 `2.34s` (4 taps) -> skip x16 **`1.13s` (`taps=4`, PASS, speed back `1.5`)**.
  - Choice scene (`devsave=82`, `--selftest-cutscene-skip=choice --choice-worker=20`): **PASS** (`choice-stop map=223 worker=20 window=2 state=2 mode=0x22 flags=0x0200 cursor=0 initial=0 picked=-1 taps=1 speed=1.5`).
  - Skip cutscene button (`devsave=6`, `--selftest-cutscene-skip=button`): **PASS** (`button shown at 4.01s at (24,835,159x41) of 1600x900, clicked once; skip x16 5.47s to control, taps=0, speed back 1.5; elapsed=9.54s`).
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/cutscene-skip-review tools/xleft.sh --host x-left sweep 7 15 27`: **3/3 PASS exact** (`7` mean `9.145`, `15` mean `6.891`, `27` mean `6.681`; median `6.891`, worst `9.145`, all within `12/255`).
- Cleanup: `tools/xleft.sh --host x-left clean --all` (removed 295M) and `tools/xleft.sh --host x-boss clean --all` (removed 2.4G); temporary `.scratch/xleft/` and `.scratch/sweep/` logs removed.

## Follow-ups

- `bvyt10` (`devsave=72`) ignores game speed above x1 due to `Sg_CanSpeedUp` and is expected to pass only once lane **B351** lands (not copied here).

## Owner check

Try in the next build with B344: during an in-engine cutscene (including multi-page unvoiced dialogue such as Calm Lands NPCs), move the mouse after 4 s and click "Skip cutscene" (or press `Ctrl+Shift+Right`). It runs at x16, advances multi-page unvoiced text cleanly via the native pacer, stops without answering any choice/number entry/save screen/battle/menu, and restores the exact previous game speed.
