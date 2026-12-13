ready 076a8527b

## What changed

- Added `tools/xboss-hold.sh`: extracted x-boss's ffx-multiplayer hold logic into a sourceable helper (`xboss_mp_holds`, `xboss_hold_acquire`, `xboss_hold_cleanup`, `xboss_hold_release`).
  - Outside a `HOLDS`, no ticket or queue directory is created and `flock -s 7` on `~/.ffxu-mp-hold.lock` is taken immediately.
  - Under a `HOLDS`, each waiter takes a monotonic ticket in `~/.ffxu-mp-hold.q/` (`0-<10-digit-seq>` when `FFXU_XBOSS_PRIORITY=release`, `1-<10-digit-seq>` otherwise) under a short `flock` on `.counter.lock`, writing `<BASHPID> <starttime> <note>` atomically.
  - Only the lowest live ticket (verified via `/proc/<pid>/stat` start time and non-zombie state) calls `flock -n -x 7`, records `.holder`, and drops its ticket. Dead or zombie tickets are skipped and removed; `EXIT`/`HUP`/`INT`/`TERM` traps interrupt sleep and clean up our ticket and holder file.
  - Waiting logs `ffx-multiplayer holds x-boss: one FFXU player at a time; you are <ord> in line (next: <note>)` (adding `; running: <holder>` when 1st in line and holder is known). A `RELEASED` line drops the ticket and falls back to `flock -s 7`.
- Updated `tools/xleft.sh` to rsync `tools/xboss-hold.sh`, forward `FFXU_XBOSS_PRIORITY` and `FFXU_XBOSS_NOTE` (defaulting to lane name), and call `xboss_hold_acquire` on `x-boss`.
- Updated `tools/release.sh` to pass `FFXU_XBOSS_PRIORITY=release` and `FFXU_XBOSS_NOTE="release-$n:$name"` to `tools/xleft.sh`.
- Documented the hold queue and release priority in `docs/dev-tools.md`.

## Tests and mutations

- Added `tools/tests/test_xboss_hold_queue.sh` (scratch `$HOME` + temp queue file only):
  1. FIFO order A, B, C under `HOLDS` (even with C polling faster than B and A), plus 1st/2nd/3rd position and `(next: ...)` messages.
  2. Release waiters (`release-165:walk`, `release-165:menu-open`) arriving after two faster-polling lane waiters go first, FIFO within release.
  3. Killed waiters (`SIGKILL` unreaped zombie + `SIGTERM` trap interrupting a 5 s poll) do not block the survivor and leave zero tickets.
  4. Pre-`HOLDS` shared holder blocks `HOLDS` waiters; appending `RELEASED` releases all waiters to concurrent `flock -s 7` with zero leftover tickets.
  5. Outside `HOLDS`: concurrent shared locks and `~/.ffxu-mp-hold.q/` is never created.
- Checks:
  - `bash -n tools/xboss-hold.sh tools/xleft.sh tools/release.sh tools/tests/test_xboss_hold_queue.sh`: exit 0.
  - `bash tools/tests/test_xboss_hold_queue.sh`: PASS (5/5 runs).
  - `bash tools/tests/test_xleft_tmc_retry.sh`: PASS.
  - `shellcheck`: not run (not installed on this host).
  - `python3 -I tools/check-privacy.py`: `privacy: clean`.
- Mutations (via `FFXU_XBOSS_HOLD_HELPER`):
  - Today's polling code (no ticket queue): `FAIL case 1 (FIFO order): got (holder-0 lane-A lane-C lane-B)`.
  - Priority disabled (`prio=1` for all): Case 1 passed, `FAIL case 2 (release priority): got (holder-0 lane-1 lane-2 release-165:walk release-165:menu-open)`.
  - FIFO gate disabled (`flock -n -x 7` without `_xboss_my_pos == 1`): `FAIL case 1 (FIFO order): got (holder-0 lane-C lane-A lane-B)`.

## Real x-boss run and cleanup

- Synced `/data/progress/ffxu/164-message-pages/linux64` to `x-boss:/data/shared/ffxu-runs/xboss-fifo`.
- Note: `--smoke` in the brief is not a self-ending player flag; running `--smoke --devsave=7` launched cleanly on `x-boss` (`bsil00`, 30 fps) and exited 0 on SIGTERM. Ran the self-ending smoke check `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/xboss-fifo tools/xleft.sh --host x-boss run --headless --fresh --timeout 120 -- --selftest-devsave --devsave=7 --assume-focus`: exit 0, `ffx selftest: PASS (selftest-devsave: developer save 7, map=70 level=/map/bsil/bsil00/)`, `log-scan: ok` (0 exceptions/errors). Queue file was `RELEASED`, so no `~/.ffxu-mp-hold.q` was created.
- Cleaned both boxes (`--host x-left clean --all`, `--host x-boss clean --all`, removed 282M on `x-boss`).
- Left in `.scratch/xboss-fifo/`: `PROMPT.md`, `STATE.md`, `REPORT.md` only.
