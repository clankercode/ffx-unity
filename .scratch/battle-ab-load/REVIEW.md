land with follow-ups
reviewed head 13ec2ce2

# Review of B222 battle-ab-load (Sonnet, medium)

No fixes needed; no code changed by the review (all plants reverted, `git status` clean). The change does what the
lane says. The one weak spot is old: the A/B test cannot see a fast-path error that stays in bone geometry (point 3).

## 1. The seam
- `FFXU_VIRTUAL_CLOCK` is read in one place: `virtual_clock_requested()` in `game.rs`. `grep` over `*.rs *.cs *.sh
  *.lua *.md *.py` (outside target/ and upstream/) finds it only in `game.rs` and `fast_paths_battle_ab.rs`. No
  script, Unity C# or doc sets it; the player never does. Only the exact value `1` counts.
- Upstream's own `FFX_HARNESS_VIRTUAL_CLOCK` is a different name, read inside ffx-rust, not touched.
- Weak point: it is not gated like `FFXU_AUDIT`, so a player who exports it by hand gets the virtual clock. Harmless
  and deliberate; no follow-up needed beyond the doc comment that exists.

## 2. The `set_fast` change
Callers of fast mode: `ffxu_set_fast` (C# `FfxGame.SetFast` has no caller besides its definition; the battle
self-test's `SetFastForward` uses `SetSpeed`, not this), `abi/core/tests.rs` (real clock, the interval is still 0
there), `fast_paths_common::fast()` (census, planted; real clock), and `fast_paths_battle_ab` (virtual, the B222
seam). The world audit (`world_audit::enabled()` = `FFXU_AUDIT`, `world_skip_audit.rs`) never calls `set_fast`
(grep: no `set_fast`/`ffxu_set_fast` in `world_audit.rs` or `world_skip_audit.rs`), so its interval is unchanged.
The old behaviour (0 raised to 1 ms by ffx-host's `frame_interval()` on a non-real clock) only ever applied to a
virtual-clock + fast run; today only the B222 test is that. For that run one vsync per update is the right value
(a 1 ms step "never got going", per the lane's v1). If the audit ever calls fast mode, it now keeps its own vsync step
as well, which matches what its non-fast runs measure. No audit change needed.

## 3. The test: does on/off still catch a real difference? Not for these faults
Planted in a scratch copy (reverted each time), test run with `--nocapture`, load 5-10:
| plant | on/control/off fast counts | result |
|---|---|---|
| `calc_element`: `s4[12] = trans[0] + 50.0` (bone translation) | skeleton_bounds fast 7643, calc_element fast 13723 | PASS, 38/38/38 events |
| `skeleton_bounds`: bounds written as zeros | fast 7643 | PASS, 38/38/38 |
| `calc_element` hook: return before the real work (`if true {..return}`), the whole call skipped | fast 13723 counted | PASS, 38/38/38 |
The test passes whenever the plant corrupts only matrices/bounds, because the recorded events are who acts, turn
order, HP/MP/KO and damage. Those come from game logic that does not read the corrupted bytes. So the A/B test
proves "the fast paths do not change battle logic over 38 events", not "the fast paths are byte-equal". That second
claim is carried by `FFXU_FAST_VERIFY` (B205: census 0 mismatches, planted 3670/0), which this test never replaced.
This is true before B222 too (the lane did not narrow it); the lane's REPORT is right that the verify census covers
correctness. Not blocking, but the test's header should not be read as a correctness proof of the paths. Follow-up
below.
What the test does still catch: a fast path that changes game logic (a wrong `fast N` count in off, a mismatch in the
first-difference lines, "too little battle", a divergent control). The `fast 0` assertions on the off run and
"no `fast 0`" on the on run hold (7643/13723 on, 0 off, 0 fallbacks).

## 4. Event 20 verdict
Reasonable, not proven. Original run (`postland-rerun-1703.log`): events on 33 / control 32 / off 38, on == control
over the common prefix, on/off part at 20. The lane's real-clock R1 under load 107-114 (`runs/R1.log`) shows the
same kind of drift: control differs from event 0 (battlers 20/21 `hp=0 max_hp=0`, i.e. the battle had not finished
loading, with a different turn order) and on/off parts at event 20 with `acting=4` vs `acting=255` and a different
damage on index 21 (76 vs 45). The event-count spread 33/32/38 in the original is also what load does. With the
virtual clock the lane has 13+ passes with 0 differences, and I saw 3 more clean (below) plus 38/38/38 in every run.
Caveat the lane states: the original off-run's event 20 line was never logged, so this is a match by kind. I agree
with "load noise".

## 5. The re-exec hazard
`tools/native.sh` (e644a868) takes `flock` on fd 8 of `$CARGO_TARGET_DIR/.ffxu-target.lock` for the whole
build/clippy/test run. The fd is inherited by cargo, the test binary and the three children the test starts via
`current_exe()` (no close-on-exec), so even an orphaned child keeps the target locked, and no other checkout can
swap the binary meanwhile. Nothing more is needed in the test. A plain `cargo test` outside native.sh has no such
protection; native.sh is the documented path.

## Runs (loads from /proc/loadavg, 1-minute, before -> after; no synthetic load; `.scratch/battle-ab-load/rv/`)
| run | load | result |
|---|---|---|
| clippy | 4.39 -> 4.28 | exit 0, no warnings |
| T1 `fast_paths_battle_ab` | 4.28 -> 5.71 | pass, 13.4 s |
| T2 | 5.71 -> 5.62 | pass, 11.2 s |
| T3 | 5.62 -> 6.07 | pass, 14.6 s |
| P1 plant calc_element +50 (no --nocapture) | 5.45 -> 7.68 | pass (see point 3) |
| P2 plant skeleton_bounds bit flip | 10.59 -> 8.35 | pass |
| P3 plant calc_element +50 (--nocapture, 38/38/38, fast 13723) | 8.00 -> 6.91 | pass |
| P4 plant skeleton_bounds zeros (38/38/38, fast 7643) | 6.61 -> 6.13 | pass |
| P5 plant calc_element skipped entirely | 8.64 -> 8.81 | pass, 38/38/38 |
| full `tools/native.sh test` | 8.71 -> 4.48 | exit 0, 18 "test result: ok" lines, no failures |
The machine was quiet (load 4-11) for all of these, so they do not repeat the lane's 70-140 load runs; those are the
lane's own, which I did not rerun (no synthetic load allowed).

## Fixes
None. No commit other than this file.

## Follow-ups
1. Add a fast-path sensitivity to the A/B test if it is meant to prove correctness: e.g. also write the fast
   paths' output (a CRC of the skeleton bounds / bone matrices) into the per-update record, so a plant like P1/P2
   fails it. Or say in the test header that byte-equality is the census's job. (Small, BACKLOG-sized.)
2. Other game-driving native tests that park and step on the real clock may have the same load sensitivity; the seam
   is there (the lane says the same).
3. `cargo fmt --check` differences in files the lane did not touch (build.rs, abi/abilities.rs): pre-existing.
