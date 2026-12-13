land with follow-ups
reviewed head 27d60b43e

# B308 xboss-fifo review (Opus, medium)

Lane head 076a8527b, merged with ffxu-dev (5718a7a40), and two review fixes on top.

## Findings

1. **No change outside a HOLDS.** Holds, with one exception, fixed in 919d95040. With no HOLDS line, or a newest line
   that is RELEASED, `xboss_hold_acquire` opens fd 7 and runs `flock -s 7`, exactly like the old block. It sets no
   traps, creates no queue directory and adds no waits. The exit codes and the "ffx-multiplayer holds x-boss" prefix
   that `release.sh:364` greps are unchanged. The exception: the lane added a second rsync of
   `tools/xboss-hold.sh` to every GPU box (x-left too) without `|| true`. Under `set -e`, a failed copy would abort an
   x-left run, and x-left never reads the helper. Fix: the helper now rides the existing best-effort `gpu-others.sh`
   rsync. On x-boss, a missing helper gives a clear refusal (exit 2) instead of a bare `source` error.
2. **The lock is held for the whole run.** Holds. `exec 7>` runs in the remote `bash -s` main shell. It is not in a
   subshell or a command substitution. `_XBOSS_HOLD_PID=$BASHPID` is that same shell, and that shell runs
   `tmc ... --wait-exit`, so fd 7 stays locked until the player exits. Players that started before the hold hold the
   lock shared, so `flock -n -x` keeps the head of the queue waiting for them (test case 4).
3. **Liveness and cleanup.** Holds:
   - Tickets carry the PID and the start time from `/proc/<pid>/stat`.
   - Zombie or dead tickets (state Z/X/x) are skipped and removed.
   - A ticket that has vanished is taken again.
   - Tickets are written as tmp files and moved into place, so a reader never sees half a ticket. Tmp names don't
     match the ticket glob.
   - The counter is taken under its own flock.
   - `.holder` only feeds the log line, and a dead holder's record is removed when read, so a stale `.holder` never
     blocks anyone.
   - The EXIT/HUP/INT/TERM traps are installed only on the HOLDS path. The remote script sets no traps of its own.
     The EXIT trap doesn't change the exit code; the signal traps exit 129/130/143.
   - Races checked: two waiters taking tickets at once, the holder exiting while others poll, and HOLDS flipping to
     RELEASED mid-wait (checked before and after the lock try; case 4).
4. **Release priority.** Holds. Only `release.sh`'s `run_check` sets `FFXU_XBOSS_PRIORITY=release`. `xleft.sh`
   forwards it `%q`-quoted, and any value other than `release` counts as normal. A lane gets priority only by setting
   the variable on purpose.
5. **Test isolation.** Fixed in 27d60b43e. Every worker runs with a scratch `HOME` and a scratch
   `FFXU_MP_QUEUE_FILE`. But a caller's exported `FFXU_XBOSS_HOLD_LOCK` or `FFXU_XBOSS_HOLD_QUEUE_DIR` would have
   pointed the workers at the real lock or queue dir. The test now unsets those variables (and the priority and note)
   first. After a rerun with both set to the real paths, the test still passed and `~/.ffxu-mp-hold.q` was not
   created.

## Fixes

- 919d95040 `review(xboss-fifo): helper copy can't fail an x-left run`
- 27d60b43e `review(xboss-fifo): queue test drops inherited hold overrides`

## Checks (on 27d60b43e)

- `bash -n` on tools/xboss-hold.sh, xleft.sh, release.sh and tests/test_xboss_hold_queue.sh: ok.
- `bash tools/tests/test_xboss_hold_queue.sh`: PASS 5 cases on each of 3 runs (about 2 s each). There are no other
  `test_xleft*`/`test_release*` tests besides the tmc one.
- `bash tools/tests/test_xleft_tmc_retry.sh`: PASS.
- Mutation rerun: release priority off (`prio=0` line removed) gives `FAIL case 2 (release priority): got (holder-0
  lane-1 lane-2 release-165:walk release-165:menu-open)`. This matches the report.
- Real runs, player 165-mod-actions, `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/xboss-fifo-review`,
  `--headless --fresh --timeout 120 -- --selftest-devsave --devsave=7 --assume-focus`:
  - x-boss: exit 0, `ffx selftest: PASS (... developer save 7, map=70 ...)`, log-scan ok.
  - x-left: the same result.
  - Both passed before and after the fixes.
  - The real queue file's newest line was RELEASED (06:44), so these runs took the no-HOLDS path.
- `python3 -I tools/check-privacy.py`: clean.
- Cleanup: both boxes cleaned (`clean --all`: x-left 203M, x-boss 250M; the lane's old x-boss folder was already gone).

## Follow-ups

- The HOLDS path has run only in the unit test, never live. The first real ffx-multiplayer HOLDS should be watched
  once: the waiting lines should show positions, release runs should go first, and `~/.ffxu-mp-hold.q` should be
  empty afterwards.
- shellcheck is not installed on this host, so it has not been run on the new helper.
- `~/.ffxu-mp-hold.q/.counter` grows forever. It holds 10 digits and is harmless, but it is never reset.
