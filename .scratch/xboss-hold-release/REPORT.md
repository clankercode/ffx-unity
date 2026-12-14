ready f751e414f

## What changed

- **Immediate hold release & non-blocking output (`tools/xleft.sh`, `tools/xboss-hold.sh`)**:
  - On `x-boss`, `tmc_launch_retry` runs with `7>&-` (so neither `tmc` nor children inherit fd 7) and redirects stdout/stderr to `$run/runner.{out,err}` on disk while fd 7 is open. Nothing writes to the ssh pipe while fd 7 is held.
  - Right after `tmc_launch_retry` returns (preserving `$status`), `xboss_hold_release` removes `.holder` and closes fd 7 before any watchdog cleanup or output replay. Post-release replay to the ssh pipe is capped by `FFXU_XBOSS_HOLD_FLUSH_TIMEOUT` (default 5 s).
  - Fixed a pre-existing bug in `xboss_hold_release`: `exec 7>&- 2>/dev/null` permanently redirected the shell's stderr to `/dev/null`; changed to `exec 7>&- || true`.
- **Remote runner cap (`tools/xleft.sh`)**:
  - Caps the held phase at `--timeout` + `FFXU_XBOSS_HOLD_MARGIN` (default 60 s) via `timeout --kill-after` around `tmc_launch_retry` plus an outer watchdog (`7>&-`, `</dev/null >/dev/null 2>&1`) and `EXIT`/`HUP`/`INT`/`TERM`/`ALRM` traps that kill the `tmc` subshell, call `xboss_hold_release`, and exit.
- **Stuck-holder scan & flock alternative (`tools/xboss-hold.sh`)**:
  - Tickets and `.holder` keep the 3-field line 1 format and append optional `data_dir=` / `player_pid=` metadata. `_xboss_scan_queue` and `_xboss_read_holder` skip and remove entries whose `tmc` `state-*.json` (`--data-dir=...`) or recorded `player_pid` has exited past `FFXU_XBOSS_HOLD_GRACE` (default 15 s). Waiting log writes on pipes use a 2 s timeout (`7>&-`).
  - **Kernel `flock` limitation & safest alternative**: Linux `flock(2)` on `~/.ffxu-mp-hold.lock` cannot be stolen while a live holder keeps fd 7 open, and unlinking the lock file risks split-brain inodes; when a stuck older holder keeps fd 7, `_xboss_read_holder` evicts `.holder` and names the stuck PID in the wait log. The safest long-term alternative (once all worktrees migrate) is a short-locked active-holders directory (`~/.ffxu-mp-hold.q/active/` guarded only for milliseconds by `.state.lock`) where exited-past-grace entries are pruned without ever stealing a kernel flock or signaling other lanes' PIDs.
- **Other heredocs reviewed (`tools/xleft.sh`)**:
  - Non-tmc headless (`~/.ffxu-headless-$n.lock`), windowed GPU (`~/x-left-gpu.lock`), and `sweep` (`~/.ffxu-headless-$n.lock`) now pass `8>&-` to children, release `exec 8>&-` immediately after the player/`sweep.py` exits (before `gpu-others.sh summary` or exit logging), and register `EXIT` cleanup. `shot` and `clean` take no locks.
- Updated `docs/dev-tools.md`.

## Tests

- `bash -n tools/xboss-hold.sh tools/xleft.sh tools/tests/test_xboss_hold_queue.sh`: exit 0.
- `bash tools/tests/test_xboss_hold_queue.sh` (5/5 runs): `xboss hold queue test: PASS (9 cases)` — existing 5 FIFO/priority/kill/RELEASED/shared cases plus:
  - Case 6: hold released immediately after `tmc` exits while the runner stays alive on a stalled 2 MB FIFO (and `tmc` does not inherit fd 7; exit code 7 preserved).
  - Case 7: killed pipe reader mid-run does not keep the lock; output preserved on disk.
  - Case 8: runner cap (`--timeout 1`, `FFXU_XBOSS_HOLD_MARGIN=1`) kills hanging `tmc`, releases lock, exits 124.
  - Case 9: `_xboss_read_holder` and `_xboss_scan_queue` respect grace and skip live wrappers whose `tmc` `state-40.json` or `player_pid` exited past grace.
- `bash tools/tests/test_xleft_tmc_retry.sh`: `xleft tmc retry test: PASS`.
- `bash tools/tests/test_repeat_run.sh`: `test_repeat_run: PASS`.
- `python3 -I tools/check-privacy.py`: `privacy: clean`.
- Unity/native checks: not run (no Unity or native files changed).

## Live check on x-boss

- Synced `/data/projects/ffx-unity/.build/player/linux64` to `x-boss:/data/shared/ffxu-runs/xboss-hold-release`.
- Ran `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/xboss-hold-release tools/xleft.sh --host x-boss run --headless --fresh --timeout 60 -- --selftest-devsave --devsave=7 --assume-focus` (pre-run `flock -n ~/.ffxu-mp-hold.lock true` exit 0; mid-run held).
- Killed only our local `ssh` child PID (`319152`, `SIGKILL`, `xleft` exit 137) mid-run. The player finished (`ffx selftest: PASS`, `state-40.json` `ended_at=2026-12-14T21:14:40`, `exit_code=0`), `runner.out`/`runner.err` recorded exit 0, and our runner released `~/.ffxu-mp-hold.lock` (verified free via `flock -n ~/.ffxu-mp-hold.lock true` over ssh; a second run killed at PID `382914` also released immediately while another lane held a shared lock, confirmed via `lslocks`).
- Cleaned up with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/xboss-hold-release tools/xleft.sh --host x-boss clean --all` (`Removed /data/shared/ffxu-runs/xboss-hold-release (214M)`). Left in `.scratch/xboss-hold-release/`: `PROMPT.md`, `REPORT.md`.
