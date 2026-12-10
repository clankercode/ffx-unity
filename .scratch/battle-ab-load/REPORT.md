ready 4cf6434a

# B222 battle-ab-load

## Cause
The test's children ran on ffx-host's **real clock** (`game.rs` `real_clock: !world_audit::enabled()`). Parking and
stepping fix *how many* updates run, but the game's per-update time step (frame limiter, `PApplication::frame`'s dt,
loader pacing) still follows the wall clock. Under load that changes what the game does, even with one update per
step. Evidence from a real-clock run under load 107-114 (`runs/R1.log`):
- the control differed from the first event: in the control, battlers 20 and 21 were still `hp=0 max_hp=0` (the
  battle had not finished loading) where the first run had `hp=125` and `hp=315`, and the turn order differed;
- off ran 34 events against 33 for the others, and parted from on at event 20.

## Fix (real fix, not a skip)
- `game.rs`: `FFXU_VIRTUAL_CLOCK=1` runs the game on ffx-host's virtual clock (`real_clock: false`), where each
  update steps game time by exactly one frame. It is a test seam; the player never sets it.
- `game.rs` `set_fast`: an interval of 0 on the virtual clock is raised to 1 ms, so a fast battle moved game time
  1 ms per update and never got going. `set_fast` now sets the interval only on the real clock, so the virtual clock
  keeps the game's own one-vsync step.
- `tests/fast_paths_battle_ab.rs`: the three children get `FFXU_VIRTUAL_CLOCK=1`; the test also prints the
  event where two runs part (both sides). `FFXU_BATTLE_AB_REAL_CLOCK=1` gives the old real-clock runs back.
- Asserts unchanged: on == control and on == off both still fail the test. I did **not** add the skip fallback: the
  control is now identical in every run, so there is nothing to skip.

## Event-20 verdict (on == control, off differs at event 20)
Not a fast-path bug, as far as I can show. With the virtual clock, 14 runs (on, control, off each) gave
**0 differences** over 33-38 events, with the fast paths really taking the calls (skeleton_bounds fast 7901,
calc_element fast 13716, 0 fallbacks, 0 in the off run). The real-clock event-20 difference reproduced only
on the real clock, under load (R1: on `acting=4 ... index=21 damage=76`, off `acting=255 ... index=21 damage=45`,
i.e. a different damage roll and a different moment, the same kind of drift that moved the control at event 0).
Caveat: I did not have the off run's event 20 from the original run 2 log (only the common prefix is printed there),
so the match is by kind, not by line. The fast paths' own correctness is covered by the verify census (B205,
0 mismatches), which this test does not replace.

## Runs (`.scratch/battle-ab-load/runs/`, load = /proc/loadavg 1-min before -> after)
Virtual clock, machine loaded with 70 busy loops (own PIDs, killed by PID):
| run | load | result |
|---|---|---|
| L1 | 78 -> 123 | pass, 33/33/33 events, no difference |
| L2 | 123 -> 124 | pass, same |
| L3 | 124 -> 140 | pass, same |
| L4 | 140 -> 117 | pass, same |
| L5 | 117 -> 108 | pass, same |
| F1 | 73 -> 100 | pass, 38/38/38 (final code) |
| F2 | 100 -> 92 | pass, same |
| F3 | 92 -> 85 | pass, same |
| F4 | 85 -> 90 | pass, same |
| F5 | 90 -> 90 | pass, same |
Quieter: v3 16.6 -> 15.6 pass (33 events); Q1 80.8 -> 14.3 pass (38); Q2 14.3 -> 11.8 pass (38).
Real clock under load, for comparison: R1 107.7 -> 114.5 **FAIL** (control differs at event 0, off at event 20).
The first virtual-clock attempt (v1, before the `set_fast` fix) failed with "too little battle" (1 event); v2
passed. L1-L5 and v3 ran before a doc-only edit and removal of a stray seed env var; F1-F5 are the final
code (commit 4cf6434a); Q1 and Q2 differ from it only by comments and formatting.

Checks: `tools/native.sh clippy` clean; full `tools/native.sh test` exit 0 (506 passed in the lib, every
integration test ok, `runs/full.log`, load 12 -> 9).

## Follow-ups
- Other game-driving native tests that park and step on the real clock may have the same load sensitivity;
  `FFXU_VIRTUAL_CLOCK=1` is available to them (check that fast mode still moves game time as the test needs).
- `cargo fmt --check` reports pre-existing differences in files I did not touch (build.rs, abi/abilities.rs).
