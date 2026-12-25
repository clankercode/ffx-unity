land

# flakes-294-reliability: review R1

Reviewed 965c990a2 (code 2a6b6eeb7) against base 71a035a77. 0 blockers, 0 majors, 4 minors. None of the three fixes
hides a product bug.

## Findings

| Severity | Where | What |
|---|---|---|
| Minor | `LoadFreeTiming.cs:77,87`, `LoadFreeTimingTests.cs:47` | `LeastCpu` also falls back to the wall clock on a Linux box with no readable `cpu.pressure` (`BugReports.cs:2340`). The comment says "not Linux" only. `CpuTimeLeavesOutWhatTheThreadDidNotRun` would then fail there, since it is skipped only off Linux. |
| Minor | `ClothFallbackTests.cs:1809` | The cut settle's limit (14) can miss a 3x slowdown now and then. One of the lane's normal readings was 4.12, about half the usual 8-9; 3x work read that way is about 12. No fault was planted in the settle. This cannot cause a false red. |
| Minor | `ClothFallbackTests.cs:869,1816` | Both cloth timings now run on one thread, so a fault in spreading the job over workers is no longer timed. The lane's report says so. |
| Minor | commit 2a6b6eeb7 | Its subject is 75 characters; the rule is 72. |

## The three fixes

1. **BossBars: tightened.** The bound went from under 4,096 B for one event to exactly 0 B over 60 pushes, with all three
   battlers moved before each. Every `Table.Set` allocates its key, so any repeated field write shows. With the rounding
   gate removed, the lane's run read 23,040 B and failed. That is 128 B a write, so the old bound would have missed it.
2. **Cloth: a real thread CPU clock.** It is `clock_gettime(CLOCK_THREAD_CPUTIME_ID)`. The platform check comes before any
   libc call, so Windows never reaches it and uses the wall clock. Limits are closer to the idle cost than before: frame 4x
   to 2.2x, cut 5x to about 1.5x. A step made 3x slower read 1.087 against 0.80 and failed.
   My own C model of the ratio, beside 12 busy threads: CPU time stayed within 0.94-1.03 of the true value, wall time
   ranged from 0.05 to 5.83.
3. **ap_share: both halves intact.** The AP checks for OFF (an active member gains, reserves gain 0) and ON (active and
   reserve gain, unjoined do not) are unchanged. The two game addresses match upstream. Confirm is held for 2 updates and
   the results' last fade takes about 32 steps, so no press is still down when control returns. The lane's old-version
   trace shows the save screen opening after a late press, which confirms the cause.

## Checks (mine, machine load 50-130)

| Check | Result |
|---|---|
| `git status --short`, before and after | clean |
| Scope | 4 C# test files, 1 Rust test, `RULES.md`, `REPORT.md`; no product code or settings |
| `check-privacy.py` | clean |
| `native.sh clippy` | exit 0 |
| `native.sh test linux --test ap_share -- --test-threads=8` | 1 passed, 0 failed, 41.12 s, not skipped |
| `unity.sh check` | `FFXU compile ok` |
| `check-test-filter.py` | ok, selects all 3 classes |
| `unity.sh test EditMode` (the brief's filter) | 155 total, 152 passed, 0 failed, 3 skipped (no HD census folder) |
| Readings in that run | jitter 0 B, real move 46,080 B; frame 0.383 (limit 0.80); cut 9.13 (limit 14) |
| `git merge-tree --write-tree ffxu-dev HEAD` | 0 conflicts with d71fcf605 |

The lane's red and green counts match its logs. Its report leaves out one result: an earlier draft of the ap_share fix
was red in 1 of 4 runs (`runs/new-held`). The committed version was green in 56 of 56, and in 12 of 12 with late presses.

## For the lead (older than this lane)

`ModHost.Api14.cs:949` compares a battler's depth with the previous update's, not with the last value written. A depth
that changes by 0.05 or less an update therefore never reaches Lua, however far it drifts. Found by reading, not run.

## Not verified

- I planted no faults myself (read-only review); those results come from the lane's scripts and result files.
- One run each of `ap_share` and the EditMode filter; the repeated runs under load are the lane's.
- Nothing was run on Windows, on x-left's editor, or on the tree merged with `ffxu-dev`.
- The full native and EditMode suites were not run.
- The report's "164 opens" in release 294's failed run was not checked.
