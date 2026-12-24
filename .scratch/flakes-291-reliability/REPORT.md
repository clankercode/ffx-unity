ready 2ba8a4619

# flakes-291-reliability: REPORT

Docs-only commits follow the last code commit (0d2e0b35e, 644a84fa6, 7e4709df6).

**(g) + B592 follow-ups, 3fffcb918.** The load budget is wall-clock time. smart-autobattle loads in about 60 ms, but 7
of 280 loads took over 500 ms at a machine load of 137-382. EditMode tests now start with a minute; the instruction cap
stops a runaway. The game's 100 ms is unchanged. New tests pin the clock's own stop of a load, and a 700 ms stall.
`CreateHost` (3 auto-battle fixtures) fails with the mod's error; `SabHostOn` already did.
Red: the stall test on a 500 ms budget; both release 291 tests on a spent budget, `EndReason` now naming the stopped
mod. That release's own `EndReason` cause stays likely, not proven.
`pattern` needed a spent budget for its `TrippedByLimit` guard (under a minute it would meet the cap).

**(b), a79d62ef5.** B543 had already fixed the throw and the 300 s hang; BACKLOG was never closed. Left over: a JSON
null page or row still threw (red: 4 cases), and each verdict was one unrepeated read. `ReadingAbility` asks again for
3 s, then FAILs with the row. The null shapes are synthetic, never seen live.

**(f), 2ba8a4619.** Not setup or assert leakage. The window fired 60 events, which allocate (230,400 B of 245,760
allowed), so other threads' bytes counted too. It now measures the call alone, at 0 B. Beside four allocating threads:
19 of 20 red before, 0 of 120 after. A number made on every poll now fails; the old bound passed it.

**Checks**

- `tools/unity.sh check`: compile ok.
- `check-test-filter.py`: ok with `filter.txt`. The brief's filter misses 3 touched classes, so it was widened.
- `tools/unity.sh test EditMode "$(cat filter.txt)"`: 969 total, 966 passed, 0 failed, 3 skipped (no game folder, no
  test relay).
- The 23 other fixtures that create a mod host (`filter-hosts.txt`): 531 total, 530 passed, 0 failed, 1 skipped.
- Stress, 5 sessions, machine load 190-382 (other projects'; no loops added): 62/62 each. Inside them `FreeStepFloor`,
  `EndReason` and `NativeCapsStopPatternDos` ran 100 times each, 0 red.
- x-left, `--selftest-save-editor-attributes --devsave=108`: PASS, one run.
- `check-privacy.py`: clean.

**Not run.** The whole EditMode suite (cancelled after 28 minutes in the queue). The merge with `ffxu-dev` f47c7f904: no
conflicts, not built.

**Next lane**

- Open, the same class as (f): `BossBarsApi14Tests.BattlerPushGatesUnchangedFieldsOnScreenCoordJitter`, 7-20 of 20 red
  beside four allocating threads.
- Runaway-mod tests now run to the cap: `ALoopOnTheLinkIsStoppedByTheBudget` took 0.5 s, now 5-9 s under load.

Left in `.scratch/flakes-291-reliability/`: `stress.sh`, `res.py`, both filters, `runs/` (logs, the probe's source).
