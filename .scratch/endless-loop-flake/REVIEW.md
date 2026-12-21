land with follow-ups

# B592 endless-loop-flake: lead review (2026-12-22)

Reviewed `git diff ffxu-dev...7d769296c` (tests, RULES, BACKLOG, REPORT). Tests-only; no runtime change.

## Verdict reasons

- Cause is measured, not guessed: the 500 ms test load budget (`RealDataIsolation.TestLoadBudgetMs`) and the
  50,000,000 cap arrive together at ~100M instructions/s; HostCreditMs 0 and OverrunMs < 0.06 ms show `ModBudget` and
  `ModHost` are right. Per the brief's step 2 the test now accepts either stop.
- `AssertStoppedByBudgetOrCap` keeps the real guarantee: a cap stop is exactly `MostInstructions` (never past it), a
  time stop is under it. The comment says why no step count below the cap is asserted.
- `TheClockAloneStopsAnEndlessLoop` pins the clock's own stop (budgets 0, restored in `finally`), far from the cap,
  plain loop and pcall loop, `TrippedByLimit` false.
- Counts: under load 20/20, quiet 20/20 (were 0/8 and 2/4).

## Follow-ups (BACKLOG)

1. `NativeCapsStopPatternDos` lost its step asserts for `pattern` and `recurse`; their stop/error asserts remain.
   A cheap guard that `pattern` stops by native checks (TrippedByLimit false) would restore some coverage.
2. The lane's REPORT follow-ups: `RealDataIsolation.cs` comment says "500 ms instead of 100"; consider a smaller
   test load budget; the `ModHost.Eval.cs`/`LuaEvalTests.cs` "about 0.7 s" comment is wrong.
3. Untracked probe files `ModdingTests.B592Probe.cs` / `B592Stops.cs` stay in the worktree only (not landed).
