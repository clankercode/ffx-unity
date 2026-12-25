ready 2a6b6eeb7

# flakes-294-reliability: REPORT

All three faults were the tests'; no product code changed.

**1. BossBars jitter, a0d96a94b.** The window fired a whole event, which allocates on this thread, so the whole
process's bytes counted. It now measures the push alone (60, every battler moved) at 0 B; the old bound was 4,096 B.
Beside four allocating threads: 95 of 100 red before, 0 of 200 after.

**2. Cloth, a0d96a94b.** Release 294 read 0.5097 against 0.50: a job over workers on the wall clock, against a
one-thread loop. New `LoadFreeTiming.LeastCpu` reads this thread's CPU time for both. Beside 12 busy threads: 16 of 20
red before, 0 of 40 after. The cut settle had the same fault: 2 of 10 before, 0 of 20 after.
Limits: frame 0.80 (loaded 1x at most 0.46, 3x at least 1.05); cut 14 (10.3, 16.0). Twice the work can pass.
A fault in spreading the step over workers no longer shows here.

**3. ap_share, 2a6b6eeb7.** No shared state. The test looked, then pressed Confirm while the game ran on. Save 11 stands
at a save sphere: a late press opened the save screen and later ones kept it there (164 opens in the failed run, 0 in
five green ones). The game is now parked between looks, on the virtual clock; Confirm stops at the results' last fade.
Before: 3 of 9 red, 4 of 4 with the thread held. After: 0 of 56, four processes at once, `--test-threads=8`.
Presses 1-12 updates late: 0 of 12 red (6 of 12 in my first version, which had passed 68 of 68).

**Planted faults.** Rounding gate removed: 23,040 B, red. Step x3: 1.09, red. None planted in the settle.

**Checks**

- `native.sh clippy`, `build linux`, `install-unity linux`: ok.
- `native.sh test linux -- ap_share --test-threads=8`: 6 passed, 0 failed.
- `unity.sh check`: compile ok.
- `check-test-filter.py`: the brief's filter misses `LoadFreeTimingTests`; ok with `|LoadFreeTiming`.
- EditMode, that filter: 155 total, 152 passed, 0 failed, 3 skipped (no HD census folder).
- `check-privacy.py`: clean.

**Not run.** The whole native and EditMode suites; Windows build (only a test changed).

**Next lane**

- 22 EditMode files read `GC.GetAllocatedBytesForCurrentThread`, which AllocCounter's notes say stays 0 in this editor:
  their zero-allocation asserts probably check nothing (three cloth tests too).
- `save_borrow`, `battle_sync_live` also press keys while the game runs; not stressed.

`RULES.md` names `LeastCpu`. Scratch keeps probes, scripts, `runs/`.
