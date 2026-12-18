# B557 wallclock-tests: timing tests measured against the machine, not the wall clock

Three lanes on 2026-12-18 (B543 review, B553 review, B544) lost runs to the same tests failing under load:

- `SmartAutobattle2Tests.B523WorstProfileOnABigBattleStaysWithinBudgetAndIsFast`: `< 50 ms` wall clock. 41 ms alone on an
  idle box; 52.3, 106.6, 115.4, 127.9 and 134 ms with the box loaded (load average 20-35).
- `SmartAutobattle2ReviewBudgetTests` (default profile worst turn): `< 25 ms` wall clock; 29.7 ms under load, passes
  alone.

Release 249 needed a third EditMode try for a flake of the same kind. The B523 BACKLOG entry already lists "(g) the
50 ms whole-turn assert is still a wall clock".

## What is known

- `Tests/EditMode/LoadFreeTiming.cs` is the shared answer: `LoadFreeTiming.Least(work, blocks)` runs the work in
  blocks, times a fixed float loop beside each, and keeps the least-loaded block. `Block.Ratio` is work / machine.
  `ClothFallbackTests` (lines ~861 and ~1802) assert on `least.Ratio / n` against a `...PerMachineMs` limit with an
  idle-box value in the message. Follow that pattern.
- The step-count asserts in these tests (`BudgetSteps < ModBudget.FreeSteps`) are already load-free. Keep them; they
  are the real guard against the mod being stopped for its budget.

## Do

1. Census: list every EditMode assert that compares a `Stopwatch` / `Elapsed*` / `*Ms` wall-clock time against a
   fixed limit (`grep -rn "Is.LessThan" Tests/ | grep -i "ms\|elapsed\|milli"` is a start; check each by eye). Write the
   list, with which ones you change and why, in the REPORT.
2. Move each one that guards speed onto `LoadFreeTiming.Least` with a ratio limit set from an idle measurement
   (limit about 3x the idle ratio, as ClothFallback does). Print the idle ratio, the measured ratio and the raw ms in the
   test output. Asserts that guard "does not hang / does not spin for the 5 s timeout" (limits of 200 ms and up on
   work that should take ~0 ms) may stay wall clock; say so in the census.
3. The two B523 tests first. The work must be repeatable for `Least` (build the host and profile once, time only the
   turn); if a turn cannot be re-run cleanly, time one turn per block with a fresh setup outside the timed part.
4. A RULES.md bullet: new speed asserts use `LoadFreeTiming`, not a wall-clock limit.

## Checks

- `tools/unity.sh check`.
- Red-first: with the box loaded (run `stress-ng --cpu 12 --timeout 120` or a parallel `cargo build` beside it, your
  own process by exact PID), the old B523 test fails and the new one passes; with a planted 3x slowdown in the timed
  work (a busy loop, scratch only, reverted) the new one fails on an idle box. Record both in the REPORT.
- `python3 -I tools/check-test-filter.py "<filter>"`, then `tools/unity.sh test EditMode "<filter>"` covering every
  class you touched. No full suite needed (tests only).
- Tests only: no player runs, no pictures.

## Not this lane

- Making the smart-autobattle turn itself faster.
- Allocation judges (`Allocations.LeastBytes`), already done in B543.
