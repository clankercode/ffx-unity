# Review and fix B342 xboss-hold-release (agy Gemini 4 Neon, high)

You own the independent review of lane B342 `xboss-hold-release`: the worktree
`/data/projects/ffx-unity-wt/xboss-hold-release` (branch `lane/xboss-hold-release`). The implementer reported
`ready f751e414f`; its report is `.scratch/xboss-hold-release/REPORT.md`; the brief is
`docs/lanes/briefs/B342-xboss-hold-release.md`. The diff is `git diff ffxu-dev...f751e414f` (`tools/xleft.sh`,
`tools/xboss-hold.sh`, `tools/tests/test_xboss_hold_queue.sh`, `docs/dev-tools.md`): the x-boss hold lock (fd 7 on
`~/.ffxu-mp-hold.lock`) is released right after the player exits, the remote runner is capped, and the queue skips
holders whose player has exited.

This is shared tooling that every lane and every progress build runs. A bug here stalls or breaks all player runs,
so correctness beats cleverness.

## Do

1. **The lock's life.** Read every path through the remote runner on x-boss: normal exit, tmc error, tmc status 75
   retries, "every instance in use" retries, the cap firing, the ssh client killed, SIGHUP/SIGTERM to the runner.
   On each, fd 7 must be closed exactly when the player is gone and never before it starts. No child (tmc, the
   player, the watchdog) may inherit fd 7. Exit codes must be preserved (the release and sweep scripts read them).
2. **The queue.** `_xboss_scan_queue` / `_xboss_read_holder` now skip holders whose `state-*.json` or `player_pid`
   is gone past a grace. Check it can never skip a live holder: PID reuse (start time checked?), a run still
   starting (no state file yet), a state file from an older run in the same data dir, ffx-multiplayer's own HOLDS
   lines and the FIFO/priority order (`FFXU_XBOSS_PRIORITY=release`). Check that the stale-holder eviction cannot
   let two exclusive holders in at once.
3. **Output.** Output goes to `runner.out`/`runner.err` while fd 7 is open and is replayed after release. Check
   nothing is lost or reordered in a way that breaks callers that parse it: `tools/release.sh` greps the run output
   for `ffx selftest` lines and tmc messages, and `tools/xleft.sh` itself prints "x-left run … exit N" and the log path.
4. **The other heredocs** (non-tmc headless slots, windowed GPU lock, sweep): the `8>&-` changes must not release a
   slot early or break `sweep` results.
5. **Portability:** bash on x-boss and x-left (the same scripts run on both); `timeout --kill-after` present on
   both; `set -u` safety; no `pgrep -f`/`pkill -f`/`killall` anywhere.
6. Fix what you find, each fix as its own commit with a test case in `tools/tests/test_xboss_hold_queue.sh` (or the
   xleft test) that fails before it.

## Checks

- `bash -n` on every changed script; `bash tools/tests/test_xboss_hold_queue.sh` 5 times in a row;
  `bash tools/tests/test_xleft_tmc_retry.sh`; `bash tools/tests/test_repeat_run.sh`.
- Live: one `--host x-boss run --headless` smoke (devsave 7) and one `--host x-left run --headless` smoke, both
  PASS with the right exit code and the `ffx selftest` line in the output, with
  `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/xboss-hold-release-review`. Repeat the dropped-ssh-client check once on
  x-boss (kill only the local ssh PID you started) and show the lock is free afterwards.
- Never touch ffx-multiplayer's processes, its queue file or another lane's runs.

## Finish

Write `.scratch/xboss-hold-release/REVIEW.md`:
- line 1 is the verdict: `land`, `land with follow-ups` or `not ready`;
- line 2 is `reviewed head <sha>`;
- then findings, fixes with commits, checks and follow-ups.

Commit it last (`git add -f` for REVIEW.md only) and stop.

## Rules

- Read `docs/lanes/RULES.md` first. Work only in this worktree. Never edit the main tree, never push, never run
  `tools/wt.sh land`.
- Long jobs run in the background; wait on their exact PID and keep working. Never end your turn to wait. If a turn
  ends on a server error, carry on from your notes.
- Players only through `tools/xleft.sh`; developer saves only; never `.scratch/owner-*` saves or
  `~/.config/unity3d/`; clean both boxes after (`--host x-left clean --all`, then `--host x-boss`).
- Never `pgrep -f`, `pkill -f` or `killall`; stop only PIDs you started and recorded.
- Before each commit: `git add`, then `python3 -I tools/check-privacy.py`, then commit, with no attribution.
