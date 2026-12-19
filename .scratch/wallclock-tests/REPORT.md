ready 6689d4375

Four speed asserts now hold `LoadFreeTiming` ratios instead of wall-clock milliseconds. Tests and RULES only. ffxu-dev (ff435dbfc) is merged (5d064afc5); every figure below is from the merged tree.

**Census** (EditMode asserts holding a wall-clock time to a fixed limit)
- Changed. Each is `LoadFreeTiming.Least` over 5 blocks and prints the idle ratio, the measured one and the raw ms:
  - `ModdingTests.B523WorstProfileOnABigBattleStaysWithinBudgetAndIsFast`: `Elapsed < 50 ms` became a ratio under 27.5 (idle 11-12).
  - `ModdingTests.SmartAutobattle2ReviewDefaultProfileNoResumePassesTheFreeStepFloor`: `< 25 ms` became under 3.5 (idle 1.3-1.6).
  - `FloraWrongPlacesTests.SolidOccluderOpenSeabedQueriesStayFastAtScale`: `< 50 ms` became under 2.4 (idle 0.96).
  - `HudAnimAvoidanceTests.BattleAvoidanceCostAndAllocationsWithBossBars`: 200 us a frame became 0.0018 (idle 0.0008-0.0011).
  A turn changes its host, so the two B523 tests build a fresh host per block through the new `Least(prepare, work)`, outside the timed part; `LoadFreeTimingTests.ABlocksSetupIsOutsideItsTime` pins that.
- Left on the wall clock: "does not hang" bounds on work that should take about 0 ms: `AutosaveKeeperTests:283,299` (500 ms), `AutosaveChocoboTests:516` (200 ms), `GcPauseWatchTests:246` (5000 ms), `Allocations.cs:370,444` (3 s wait loops).
- Left, with the reason: `PrimerScanTests:284` (under 2000 ms, "not seconds"; Ignored unless `FFXU_PRIMER_SCAN_DIR` names developer-save copies, so no idle figure to set a ratio from); `HairColdPrepTests:361-378`, `ClothGarmentTests:633-753`, `LuaEvalTests:691-693` (is-zero and lower bounds); `Rooms3DTests:285` (one figure within another). Other hits read a simulated clock or only log ms.

**Red-first** (scratch copies of the old tests, never committed)
- Loaded: 32 busy loops of mine, one pinned to each logical CPU, by exact PID, 55 s. The old worst-profile test is red on 30 turns of 30 (mean 112.6 ms, most 512.7 ms); the new one keeps 16-18 against 27.5. The old review limit is red on 1 host of 12; the new one keeps 2.0 against 3.5. Flora 1.15 and HUD 0.00135 stay green.
- A 3x busy loop planted in each timed work, no load of mine: 33.8, 4.5, 2.9, 0.0026: all four red.
- Limits sit at 1.6-2.5x idle, under 3x, so that plant is over them. Before the merge, with no load of mine, the old worst test was red on 5 of 30 turns (88-154 ms).

**Checks** (committed tree 6689d4375)
- `tools/unity.sh check`: FFXU compile ok.
- `python3 -I tools/check-test-filter.py "<filter>"`: ok, all 5 changed classes selected.
- `tools/unity.sh test EditMode "<filter>"`: 524 run, 523 passed, 0 failed, 1 skipped (`Api41EveryFieldResolvesByItsBattleMapWhenTheGameIsThere`, needs the game). Idle: 12.6, 1.4, 0.972, 0.00077.

Filter: `ModdingTests|LoadFreeTimingTests|FloraWrongPlacesTests|HudAnimAvoidanceTests|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests`.

Evidence: `.scratch/wallclock-tests/evidence/`. No player runs; nothing on x-left or x-boss.
