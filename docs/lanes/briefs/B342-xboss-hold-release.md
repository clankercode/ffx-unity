# B342 xboss-hold-release: the x-boss hold lock never outlives its run

Owner (2026-12-14 20:5x): "with the long lock, it'd be ideal if we had a way to avoid that."

## What we know

- On x-boss, `tools/xleft.sh` runs a remote `bash -s` (the heredoc around lines 170-240) that sources
  `tools/xboss-hold.sh` and calls `xboss_hold_acquire` (fd 7 on `~/.ffxu-mp-hold.lock`, shared or exclusive, FIFO
  tickets in `~/.ffxu-mp-hold.q/`). Then it runs `tmc_launch_retry ... --wait-exit`. `xboss_hold_release` exists
  (`xboss_hold_cleanup; exec 7>&-`) but is never called: fd 7 stays open until the remote shell exits.
- 2026-12-14: three finished runs held the lock for ~50 min. Their ssh client had gone away first, and the runner was
  blocked writing output to a dead pipe (wchan `anon_pipe_write`). Every later x-boss run waited. The lead killed
  them by PID.
- `~/.ssh/config` has ControlMaster auto / ControlPersist 10m, so a dead client does not always close the remote side
  promptly.

## Do

1. Release the hold as soon as the player has exited: call `xboss_hold_release` right after `tmc_launch_retry`
   returns (keep its status), before any copying, logging or output that could block.
2. Cap the remote runner: a timeout of the run's `--timeout` plus a margin; past it, release the hold and exit.
3. Make the remote runner's output unable to block the hold: after tmc exits, nothing that writes to the ssh pipe
   may run while fd 7 is open. If writes can still block later, redirect them to the run's log on the box.
4. Make the queue robust to a stuck holder: a holder whose tmc instance (or player PID) has exited for more than a
   short grace period no longer counts. Do this in `xboss-hold.sh`'s scan, so the stuck holder gets skipped (the
   flock itself cannot be stolen; if that's the only way, say so and propose the safest alternative in the report).
5. Same review for the other remote heredocs in `tools/xleft.sh` (sweep, clean) that might take fd 7 or other locks.

## Tests

- `tools/tests/test_xboss_hold_queue.sh` grows cases: the hold is released after tmc exits while the runner lives on;
  a runner whose stdout pipe is dead (reader killed) does not keep the lock; the timeout releases it. Use local
  stand-ins for tmc and ssh (no real x-boss needed for the unit tests). Run every tools/tests script you touch.
- One live check on x-boss: `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/xboss-hold-release tools/xleft.sh --host x-boss
  run --headless ...` a short smoke. Then kill only the local ssh client you started (its exact PID) mid-run, and
  show that the lock is free within the grace period (`flock -n ~/.ffxu-mp-hold.lock true` over ssh). Nothing else
  on x-boss may be touched.

## Report

Write `.scratch/xboss-hold-release/REPORT.md`: line 1 `ready <sha>` or `blocked <sha>`; what changed, the tests and
their output, the live check. Commit it with `git add -f`, last, and stop.

## Rules

- Read `docs/lanes/RULES.md` first. Work only in `/data/projects/ffx-unity-wt/xboss-hold-release`. Never edit the
  main tree, never push, never run `tools/wt.sh land`.
- No Unity or native changes are expected. If you change none, you don't need the Unity or native checks.
- Players only through `tools/xleft.sh`, developer saves only, windowed or headless; clean up afterwards
  (`--host x-boss clean`).
- Never `pgrep -f`, `pkill -f` or `killall`; stop only PIDs you started. Never touch ffx-multiplayer's processes or
  its queue file, or another lane's runs.
- Long jobs run in the background; wait on their exact PID. Never end your turn to wait.
- Before each commit: `git add`, then `python3 -I tools/check-privacy.py`, then commit, no attribution.
