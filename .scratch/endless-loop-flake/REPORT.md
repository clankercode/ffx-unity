ready 75aa59368

# B592 endless-loop-flake: REPORT

**Cause (probe-measured).** `ModBudget` and `ModHost` are right (`BudgetMs` 500, `HostCreditMs` 0.000, `OverrunMs`
under 0.06 ms at every timed stop). The fault is the 500 ms: since batch 252 every EditMode test sets
`ModHost.LoadBudgetMs = 500` (`RealDataIsolation`), and a tight Lua loop runs 94-102 million instructions a second
in the editor, the 50,000,000 cap falls at about the same moment as the budget. A few percent of speed decides:
quiet (4.95 GHz), 46.9-49.6M steps and a clock stop, or exactly 50,000,000 and a cap stop; with busy loops
(4.12 GHz), 41-44M, never the cap. So a fast thread causes it, and CPU load hides it.

**Change, tests only** (`ModBudget`, `ModHost`, `MostInstructions` untouched).

- ab7c15fdf: `AnEndlessLoopIsStoppedWithinItsBudget` and `NativeCapsStopPatternDos` (same race on `coro`) keep
  their checks (stopped, "budget" in the error, the fine mod running) and assert the budget's guarantee: a cap
  stop is exactly the cap, a time stop under it. New `TheClockAloneStopsAnEndlessLoop`: a spent budget stops both
  loops by the clock at 20,224 steps.
- 989d09708: cause and rule in BACKLOG (e) and RULES (B557). 75aa59368: `ffxu-dev` merged.

**Counts** (x-boss, one `tools/unity.sh test EditMode` session each).

- Before the fix: quiet, 2 of 4 sessions red ("less than 50000000, but was 50000000"); 12 busy loops, 0 of 8.
- After the fix: 16 busy loops, 20 of 20 green (60/60 tests); quiet, 20 of 20 green (60/60 tests).

A probe with the same assertions: quiet, 20 of 54 stops hit the cap; loaded, 0 of 18; all accepted. One more
loaded session died in Unity's build backend before running a test; rerun passed.

**Checks on the merged tree.** `tools/unity.sh check`: compile ok. `python3 -I tools/check-test-filter.py --base
ffxu-dev "ModdingTests|ModBudget"`: ok. `tools/unity.sh test EditMode "ModdingTests|ModBudget"`: 481 total, 480
passed, 0 failed, 1 skipped (`Api41EveryFieldResolvesByItsBattleMapWhenTheGameIsThere`, no game folder here).

**Not known to work.** The release gate itself (not run here); its fast thread is inferred, not measured.

**Next lane notes.**

- `RealDataIsolation.cs` says an endless loop stops "after 500 ms instead of 100": true, and at the cap. A smaller
  test load budget would keep timing tests clear of it (left alone: widens the filter check).
- `ModHost.Eval.cs` and `LuaEvalTests.cs` say "about 0.7 s" to reach the cap: 0.5 s here.
- Under 16 busy loops, 1 of 21 sessions aborted at start ("Scripts have compiler errors", no error line).

Left uncommitted in `.scratch/endless-loop-flake/`: `b592-run.sh`, `harness/`, `runs/`.
