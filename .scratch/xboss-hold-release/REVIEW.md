land
reviewed head d5aefeb21

## Summary

Reviewed `ffxu-dev...f751e414f` (`tools/xleft.sh`, `tools/xboss-hold.sh`, `tools/tests/test_xboss_hold_queue.sh`, `docs/dev-tools.md`) across all five audit areas (lock lifetime, queue/stale-holder scan, output preservation, other lock-taking heredocs, and portability). Found three real defects, fixed each in its own commit with failing-before regression tests, and verified with repeated unit tests and live smoke/dropped-ssh checks on `x-boss` and `x-left`.

## Findings and Fixes

1. **Stale `state-*.json` from an older run in the same `data_dir` could evict a live holder or live queued waiter; dirty `tmc stop` and `game_pid` reuse were unchecked** (`tools/xboss-hold.sh`).
   - `_xboss_parse_entry` ignored `acquired=`, tickets recorded no creation timestamp, and `_xboss_tmc_state_check` matched any `state-*.json` with `--data-dir=<dir>` regardless of age. An older exited state file for the same `data_dir` could immediately evict a newly acquired holder (before its `tmc` wrote a fresh state file) or a queued waiter that had not launched `tmc` yet. `xboss_hold_set_player_pid` also overwrote `acquired` on re-write, dirty `tmc stop` records with live `remaining_pids` were treated as exited, and `game_pid` liveness did not check `/proc` start time against `started_epoch`.
   - **Fix (`f628c271f`)**: Record `created=` on tickets, preserve `_XBOSS_HOLD_ACQUIRED` across `.holder` updates, parse `acquired=`/`created=` as `_xboss_entry_min_epoch`, ignore `state-*.json` predating `min_epoch - 2` (or with `exit_ep < min_epoch`), keep dirty stops with live `remaining_pids` active, and compare `/proc/<game_pid>/stat` start time against `started_epoch` to detect PID reuse.
   - **Tests**: Case 10 (`10a`–`10d`) in `tools/tests/test_xboss_hold_queue.sh` (failed on `10a` before fix).

2. **Non-atomic `.holder` eviction race in `_xboss_read_holder`** (`tools/xboss-hold.sh`).
   - `_xboss_read_holder` ran `rm -f -- "$qdir/.holder"` unconditionally after `_xboss_entry_exited_past_grace` (which forks `python3`). If the old holder released fd 7 and a new live holder took the lock and replaced `.holder` during that scan window, the scanner deleted the new live holder's `.holder`.
   - **Fix (`1de904078`)**: Serialize `_xboss_write_holder` and a new PID+start-checked `_xboss_remove_holder_if_matches` under `.counter.lock` (using `7>&-` on `flock`), and use it from `_xboss_read_holder` and `xboss_hold_cleanup` (without creating `.ffxu-mp-hold.q` outside `HOLDS`).
   - **Tests**: Case 11 (`11a`–`11b`) in `tools/tests/test_xboss_hold_queue.sh` (failed on `11a` before fix; `11b` also verifies kernel `flock -x 7` prevents two exclusive holders even after `.holder` eviction).

3. **Detached `tmc` player could outlive fd 7 release on runner cap or `HUP`/`INT`/`TERM`/`ALRM`, and player's own exit 124/137 was misreported as runner cap** (`tools/xleft.sh`).
   - `tmc launch --wait-exit` spawns `tmc native-run` in a detached systemd scope (`start_new_session=True`), so killing only `tmc_pid` on cap firing or signal left the player running while `xboss_hold_release` closed fd 7. Additionally, `runner_cleanup` did not wait for `tmc_pid`, `status == 124 || 137` unconditionally printed `x-boss runner cap (...) reached` even for the player's own `--timeout` (124) or OOM (137), `ALRM` exited without replaying `runner.err`, the watchdog did not verify PID start time before signaling, and the non-x-boss exit logger did not validate `FFXU_XBOSS_HOLD_FLUSH_TIMEOUT`.
   - **Fix (`d5aefeb21`)**: Write `runner.rc` inside the `timeout` wrapper so normal `tmc` completion (including player timeout 124 / OOM 137) is distinguished from the runner cap; add `stop_tmc_child_and_instance` to terminate `$tmc_pid` (and its process group) and run `tmc stop --game ffxu -i <N>` for this run's unique `--data-dir` before `xboss_hold_release` when the cap fires or `HUP`/`INT`/`TERM`/`ALRM` arrives; flush `runner.{out,err}` after hold release on `ALRM`; guard watchdog kills with `_xboss_pid_alive` + start time; validate `flush_timeout` on the non-x-boss exit logger.
   - **Tests**: Cases 12–15 in `tools/tests/test_xboss_hold_queue.sh` (failed on Case 12 before fix; covers player exit 124, cap stopping detached `tmc` while fd 7 is still held, `SIGTERM`/`SIGHUP` stopping detached `tmc` while fd 7 is still held, and status 75 + "every instance in use" retries on x-boss).

## Verified Areas (No Defects Found)

- **Output**: `runner.out` (stdout) and `runner.err` (stderr) are replayed cleanly after fd 7 release, preserving `Log:`, `x-boss run ... exit N`, `tmc` retry/status lines, and `ffx selftest:` lines expected by `tools/release.sh` and `tools/repeat-run.sh`.
- **Other heredocs**: Non-tmc headless slots, windowed GPU lock, and `sweep` close fd 8 in children (`8>&-`), keep fd 8 locked in the parent shell for the full run, release via `exec 8>&-` immediately after the child exits, register `EXIT` cleanup, and preserve exit status.
- **Portability**: Both `x-boss` and `x-left` run GNU bash 5.3.9 and uutils `timeout` 0.10.0 (`--kill-after` supported on both); `set -u` safe; no `pgrep -f`, `pkill -f`, or `killall` anywhere.

## Checks

- `bash -n tools/xleft.sh tools/xboss-hold.sh tools/tests/test_xboss_hold_queue.sh tools/tests/test_xleft_tmc_retry.sh tools/tests/test_repeat_run.sh`: exit 0.
- `bash tools/tests/test_xboss_hold_queue.sh` (5/5 consecutive runs): `xboss hold queue test: PASS (15 cases)`.
- `bash tools/tests/test_xleft_tmc_retry.sh`: `xleft tmc retry test: PASS`.
- `bash tools/tests/test_repeat_run.sh`: `test_repeat_run: PASS`.
- `python3 -I tools/check-privacy.py`: `privacy: clean`.
- Live `x-boss` smoke (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/xboss-hold-release-review tools/xleft.sh --host x-boss run --headless --fresh --timeout 60 -- --selftest-devsave --devsave=7 --assume-focus`): exit 0, `x-boss run .scratch/20261214-213358-1023989 exit 0`, `log-scan: ok`, `ffx selftest: PASS (selftest-devsave: developer save 7, map=70 level=/map/bsil/bsil00/)`.
- Live `x-left` smoke (same command with `--host x-left`): exit 0, `x-left run .scratch/20261214-213408-1030560 exit 0`, `log-scan: ok`, `ffx selftest: PASS (selftest-devsave: developer save 7, map=70 level=/map/bsil/bsil00/)`.
- Live dropped-ssh-client check on `x-boss`: pre-run `flock -n ~/.ffxu-mp-hold.lock true` exit 0; mid-run exit 1 (held); sent `SIGKILL` to our local `ssh` child PID (`1049646`, `xleft.sh` exit 137); remote player completed (`EXITED with code 0`, `ffx selftest: PASS`, `runner.err` recorded `exit 0`); post-run `flock -n ~/.ffxu-mp-hold.lock true` over ssh exit 0 (lock free).
- Cleaned both boxes (`--host x-left clean --all`, then `--host x-boss clean --all`) and removed local `.scratch/xleft`.

## Follow-ups

- As noted in `REPORT.md`, if an older pre-B342 runner process ever stalls while holding kernel `flock` fd 7 on `~/.ffxu-mp-hold.lock`, the stale-holder scanner evicts `.holder` and reports the stuck PID but cannot steal the kernel `flock`. Moving to a short-locked active-holders directory after all worktrees land B342 remains an optional future follow-up if needed.
