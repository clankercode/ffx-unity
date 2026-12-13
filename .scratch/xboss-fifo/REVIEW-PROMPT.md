# Review and fix B308 xboss-fifo (medium effort)

You own the independent review of lane B308 `xboss-fifo`: the worktree `/data/projects/ffx-unity-wt/xboss-fifo`
(branch `lane/xboss-fifo`). The implementer (agy, Gemini 4 Neon) reported `ready 076a8527b`; its report is
`.scratch/xboss-fifo/REPORT.md`; the brief is `docs/lanes/briefs/B308-xboss-fifo.md`. The diff,
`git diff ffxu-dev...076a8527b` (shell only, +689/-19):
- new `tools/xboss-hold.sh`: the x-boss hold logic as a sourceable helper; under an ffx-multiplayer `HOLDS`, waiters
  take numbered tickets in `~/.ffxu-mp-hold.q/` (`0-` release, `1-` others) and only the lowest live ticket takes
  `flock -x` on `~/.ffxu-mp-hold.lock`; outside a HOLDS the shared lock as before;
- `tools/xleft.sh` rsyncs and sources it on x-boss; `tools/release.sh` sets `FFXU_XBOSS_PRIORITY=release`;
- `tools/tests/test_xboss_hold_queue.sh` on a scratch `$HOME` and a scratch queue file.

**Every player run by every lane and every release goes through `tools/xleft.sh`.** A bug here stalls or breaks all
of them, so read the whole of `tools/xboss-hold.sh` and the changed parts of `xleft.sh` line by line.

## Do

1. **No change outside a HOLDS.** With no HOLDS line, or a RELEASED newest line, a run takes the shared lock exactly
   as `ffxu-dev`'s `xleft.sh` does today: no queue directory, no new waits, same exit codes, same output a caller
   parses. x-left runs are untouched.
2. **The lock is held for the whole player run.** fd 7 must stay open (and locked) until the player exits, in the
   same shell that runs it; check `xboss_hold_acquire`'s fd handling, subshells, `exec` and traps. Players already
   running when a HOLDS starts are still waited for.
3. **Liveness and cleanup.** Tickets of dead or zombie waiters are skipped and removed; PID reuse is guarded (start
   time); a ticket is removed on normal exit and on HUP/INT/TERM; a stale `.holder` file never blocks anyone; the
   traps don't replace traps `xleft.sh` already sets (check the remote script for existing `trap` lines) and don't
   change its exit code. Races: two waiters taking tickets at once, the holder exiting while waiters poll, the
   queue file flipping HOLDS ↔ RELEASED mid-wait.
4. **Release priority**: `release.sh` sets it only for its own player checks; lanes can't get it by accident.
5. **Tests.** Each new test fails without its change: rerun one mutation yourself (the report names three).
   Make sure the test never touches the real `~/.ffxu-mp-hold.lock`, `~/.ffxu-mp-hold.q/` or ffx-multiplayer's
   queue file.
6. Fix what you find, each as its own commit with a test where one fits.

## Checks

- `bash -n tools/xboss-hold.sh tools/xleft.sh tools/release.sh tools/tests/test_xboss_hold_queue.sh`;
  `bash tools/tests/test_xboss_hold_queue.sh` (3 runs); `bash tools/tests/test_xleft_tmc_retry.sh`; any other
  `tools/tests/test_xleft*.sh` / `test_release*.sh`.
- One real run each way, with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/xboss-fifo-review` (sync
  `/data/progress/ffxu/165-mod-actions/linux64` first):
  `tools/xleft.sh --host x-boss run --headless --fresh --timeout 120 -- --selftest-devsave --devsave=7 --assume-focus`
  and the same with `--host x-left`. Both PASS.
- **Never edit ffx-multiplayer's real queue file** (`/data/ff33-wt/notes/mp-common/...`); test the HOLDS path only
  with a scratch queue file (find how `xleft.sh` names it; an environment override if one exists, else the test's
  way).

## Finish

Write `.scratch/xboss-fifo/REVIEW.md`:
- line 1 is the verdict: `land`, `land with follow-ups` or `not ready`;
- line 2 is `reviewed head <sha>`;
- then findings, fixes with commits, checks, follow-ups.

Commit it last (`git add -f` for REVIEW.md only) and stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- Commit each working step. Players only through `tools/xleft.sh`; developer saves only; never `.scratch/owner-*`
  saves or `~/.config/unity3d/`. Never touch windows on this machine's desktop. Clean both boxes after
  (`--host x-left clean --all`, then `--host x-boss`).
- Never push, never run `tools/wt.sh land`, never edit the main tree. If `ffxu-dev` moves, merge it (keep both sides).
- Processes: never `pgrep -f`, `pkill -f` or `killall`. Stop only PIDs you started and recorded. Long jobs run in the
  background; wait on their exact PID and keep working. Never end your turn to wait.
- Before each commit: `git add`, `python3 -I tools/check-privacy.py`, commit, with no attribution.
