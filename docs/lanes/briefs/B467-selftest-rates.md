# B467 selftest-rates: every failing self-test says how fast the player was running

From the B456 review (BACKLOG, B456 follow-up 3): the save 72 skip self-test timed out on wall time while the
player drew at about 1.3 fps on a busy box, and the FAIL line gave no hint of that. A timeout on a starved box looks
the same as a real hang.

## What is known

- Every self-test, bench and failure path ends through `Runtime/SelfTests/SelfTestExit.Quit(exitCode)` (B229/B236;
  `QuitCodesTests` guards it). About 120 self-tests use `--selftest-timeout` with their own `Finish(...)` lines
  ("ffx selftest <name>: FAIL (...)").
- The game's update count and Unity's frame count are both available at runtime (see `Runtime/Debug/` FPS card,
  B408 fps-ticks, and B433 frame telemetry for the existing counters; reuse them, add no new per-frame work).

## Do

1. One shared place (`SelfTestExit.Quit` when `exitCode != 0`, or a helper it calls): log one line
   `ffx selftest rates: updates/s <n>, fps <n>, over the last <s> s (and since start: ...)` before the player quits.
   Fix the class: every failing self-test gets it, none is edited one by one.
2. Cheap: no allocation per frame, no new MonoBehaviour per test; a ring or two counters sampled once a second is
   enough. Nothing runs when no self-test is active.
3. EditMode tests that fail first: the rates text for given counts (pure function), and a source-scan or unit test
   that `SelfTestExit.Quit(non-zero)` writes the line.
4. `docs/dev-tools.md`: one sentence where self-test FAIL lines are described.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "SelfTest|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`.
- One live failing run on x-boss or x-left (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/selftest-rates`, developer save
  only): any self-test with `--selftest-timeout 5` so it fails; the log shows the rates line. Text-only lane, no pictures.

## Not this lane

- Changing any test's timeout to count game updates (B456 follow-up 2) or the 7b@4 native probe (follow-up 1).
