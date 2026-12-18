land with follow-ups
reviewed head bc08789b0

Review of lane B557 wallclock-tests (glm-5.4, medium). Tests and RULES only. The worktree head at the start was 06b488312
(the review prompt on top of bc08789b0). ffxu-dev moved twice during the review and is merged (8da72e209 in c2ea1341b,
41b91353b in 6dce2305c, 88ca3025c docs only in 04cf880a9); no file in common with the lane.

**Findings and fixes**

1. The review-turn limit failed once in ten loaded runs, so it was a flake (fixed, f657f9969).
   - Under 32 busy loops of mine, one pinned to each logical CPU, `SmartAutobattle2ReviewDefaultProfileNoResumePassesTheFreeStepFloor`
     read 3.82 against 3.5: 14.9 ms of turn for a 3.90 ms machine loop. Its five blocks were five turns, run one after another
     in about 100-250 ms, so one burst of load sat on all five and the least of them could not drop it. Not a GC collection:
     one block of 72 had one.
   - Fix: rounds. Each round takes one block of each of the four turns, so a turn's blocks are spread over the whole
     measurement (about 1.1 s idle, about 3 s loaded) and a burst has to last the whole test to reach every block of a turn.
     The test keeps the least ratio of each turn and holds the worst of the four to the limit, as before.
   - The test now builds its host inline and calls `Least(work, blocks: 1)`; only the worst-turn test still uses
     `Least(prepare, work)` (five blocks one after another, limit 27.5, 0 of 20 loaded runs red, 62% of its limit at most).
2. The HUD frame limit sat close under load: highest of ten loaded runs 0.00137 against 0.0018 (76%). No run was red, but
   the loaded figure is 1.3x the idle one (the float loop loses more than `HudFollowLayout.Place` to SMT contention), so the
   limit is now 0.0021 (f657f9969): 1.9x idle, 1.5x the highest loaded run, under the planted 0.0026.
3. Under load the ratios have a floor about 1.2-1.3x idle for the two turn tests (the work is slowed more than the loop), so a
   limit is read against the loaded median, not the idle one. All four limits stay under the planted 3x.
4. The RULES.md bullet had no word on several such works sharing one measurement; it now says they take their blocks in
   rounds, with the reason, and names the three figures to print and what may stay on the wall clock (b921c9958).
   It is one bullet, and it points at LoadFreeTiming.
5. Nothing else to fix. The step-count asserts hold in both B523 tests: the review test's `worstSteps < ModBudget.FreeSteps`
   is the line it had on ffxu-dev; the worst-turn test's is the same reading (the mod's BudgetSteps, after the turn's settle)
   against the same floor, now once per block instead of once. `B523PostlandWorstProfileResumesAreMeasured`
   is byte-identical to ffxu-dev's; prepare runs before the block's machine reading (`ABlocksSetupIsOutsideItsTime` pins
   the order), and each block's host costs are inside the timed block, so a uniform slowdown of the work is still seen
   (the planted 3x is red on all four).

**Ratio table (point 1)**. Work ms for each ms of the machine loop; 10 runs idle, 10 under my load (32 pinned busy loops,
started and killed by PID, only while the editor ran tests). The box's load average was 7-38 before the runs and up to 60
during (`.scratch/wallclock-tests/review/loads.txt`).

Before the fix (lane head 06b488312):

| test | limit | idle min / median / max | loaded min / median / max | red loaded |
| --- | --- | --- | --- | --- |
| worst turn (B523) | 27.5 | 11.0 / 11.5 / 12.2 | 13.3 / 16.6 / 19.2 | 0 of 10 |
| review turn (default profile) | 3.5 | 1.4 / 1.5 / 1.7 | 1.6 / 2.05 / 3.8 | 1 of 10 (3.82) |
| flora 60k open-seabed queries | 2.4 | 0.953 / 0.970 / 0.978 | 0.673 / 1.02 / 1.159 | 0 of 10 |
| HUD `Place` a frame | 0.0018 | 0.00107 / 0.00108 / 0.00110 | 0.00080 / 0.001175 / 0.00137 | 0 of 10 |

After the fix (f657f9969):

| test | limit | idle min / median / max | loaded min / median / max | red loaded |
| --- | --- | --- | --- | --- |
| worst turn (B523) | 27.5 | 11.0 / 11.35 / 11.7 | 10.5 / 16.2 / 17.0 | 0 of 10 |
| review turn (default profile) | 3.5 | 1.4 / 1.4 / 1.5 | 1.3 / 1.7 / 2.0 | 0 of 10 |
| flora 60k open-seabed queries | 2.4 | 0.969 / 0.970 / 0.991 | 0.638 / 1.15 / 1.16 | 0 of 10 |
| HUD `Place` a frame | 0.0021 | 0.00108 / 0.001085 / 0.00111 | 0.00078 / 0.001355 / 0.00138 | 0 of 10 |

- Limits as a share of their limit after the fix, at the highest loaded reading: worst 62%, review 57%, flora 48%, HUD 66%.
- Planted 3x (a busy loop in each timed work, no load of mine), read again on the fixed tree and restored: 34.9, 4.6,
  2.948, 0.00264. All four red, each over its limit.
- No limit needed widening over its planted figure, so no test had to be swapped.

**Census (point 3)**. Grepped Tests/EditMode for Stopwatch, Elapsed, realtimeSinceStartup, DateTime, `*Ms <` and
`[Timeout]`/`[MaxTime]`. The REPORT's list holds:
- Speed asserts on LoadFreeTiming ratios: the four above.
- Left on the wall clock, each a "does not hang" bound on work that should take about 0 ms: `AutosaveKeeperTests:283,299`
  (500 ms), `AutosaveChocoboTests:516` (200 ms), `GcPauseWatchTests:246` (5000 ms), `Allocations.cs:370,444` (3 s loops
  that wait for a condition). None of them reads as speed.
- `PrimerScanTests:284` (2000 ms): Ignored unless `FFXU_PRIMER_SCAN_DIR` is set, so no idle figure to make a ratio from.
  Left, with the REPORT's reason.
- `HairColdPrepTests`, `ClothGarmentTests`, `LuaEvalTests`: is-zero and lower bounds. `B523PostlandWorstProfileResumesAreMeasured`
  and `Rooms3DTests:285` only log ms or compare one figure with another.
- Two LoadFreeTiming tests hold `< 125 ms` on trivial work (`ABlocksSetupIsOutsideItsTime`, `LeastIsTheCheapestBlock...`):
  a does-not-hang bound, left.

**Checks** (all three on the lane with ffxu-dev at 41b91353b merged, head 6dce2305c; the last merge, 04cf880a9, is docs only)
- `tools/unity.sh check`: FFXU compile ok, exit 0.
- `python3 -I tools/check-test-filter.py --base ffxu-dev "<filter>"`: ok, exit 0.
- `tools/unity.sh test EditMode "<filter>"`: exit 0. From the result XML: total 532, passed 531, failed 0, skipped 1
  (`Api41EveryFieldResolvesByItsBattleMapWhenTheGameIsThere`, needs the game), 31.9 s. Figures: worst 11.2, review 1.4,
  flora 0.966, HUD 0.00075.
- The same filter on the first merge (8da72e209, head c2ea1341b): 532 / 531 / 0 / 1. The run before it exited 6 on a Unity
  build-backend crash ("Request cancelled while reading the binlog", no C# error, empty result file); the rerun passed.
- Privacy: `tools/check-privacy.py` clean before each commit.

Filter: `SmartAutobattle2|FloraWrongPlaces|HudAnimAvoidance|LoadFreeTiming|ModdingTests|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests`
(`ModdingTests` is the class both B523 tests live in, which the prompt's four names do not select; the last five are the
classes the lane's REPORT ran with. The filter check lists 5 changed classes, all selected.)

**Follow-ups**
1. The limits were read on this box's CPU. The ratios depend on the CPU, so the B556 x-left builds must read them there
   before they are trusted: if x-left's loaded figures run over a limit, raise that limit, keeping it under its planted figure.
2. First-use JIT of a turn is no longer timed. Each turn's first call is its block of round 0; with five blocks a turn,
   the least throws that block away unless it is the cheapest, as it did before this review with five turns in a row.
   A turn that got slower only in its first call would not be caught; the step-count assert still holds there.
3. Flora and HUD take their five blocks in about 50 ms, so one burst can sit on all five; not seen in 20 loaded runs
   (highest 48% and 66% of their limits).
4. The worst-turn test still runs its five blocks one after another: 0 of 20 loaded runs red.
5. ffxu-dev keeps the old B523 wall-clock flake until this lane lands (batch 223's POSTLAND was red on it).

**Commits on top of bc08789b0**: b921c9958 (RULES bullet), f657f9969 (review test in rounds, HUD limit 0.0021),
c2ea1341b / 6dce2305c / 04cf880a9 (ffxu-dev merges), then this file.

Evidence: `.scratch/wallclock-tests/review/` (result XML per run, figures, loads, check and test logs). No player runs, no
pictures; nothing on x-left.

owner check: none
