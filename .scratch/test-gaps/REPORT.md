ready 2f569bc99

# B228 test-gaps

## 1. FireRuntime merge loop
Seam (smallest): the per-entry decision in `FireRuntime.StepCataloguedFires` (skip / mirrored half / primary) moved into
`internal static FireRuntime.ClassifyCatalogued(levelKey, entries, kinds)`; the step loop now reads its result, so the
tests drive the runtime's own logic, not a copy. The partner-search loop after it is unchanged.
New `FireRuntimeMergeTests` (7 tests, EditMode):
- three candle wicks 2.4 u apart (guad06) stay three fires; candles on the same spot never merge (OneFirePerEntry);
- two mirrored halves of the guad03 fireplace within 3 u: the second is a MirroredHalf (hidden, no fire); 3.5 u apart: two fires;
- an inactive half is skipped, not merged; a torch next to a campfire (bsvr01, other program) does not merge;
- a program the room doesn't list beside a candle is skipped and the candle stays its own fire; torch/candle pairs never stack.
Catches: StacksWith/OneFirePerEntry dropped from the runtime loop, radius change, inactive entries merging, cross-program merges.

## 2. Battle A/B vs planted faults
Chose the brief's fallback (a per-update CRC would need a new native export for what the census already does).
`fast_paths_battle_ab.rs` header now says the events never read the fast paths' bytes and the B205 census owns byte-equality.
Planted in the worktree (reverted each time), `tools/fast-paths-census.sh --saves 7b6:bsil --updates 300`:
| fault | mismatches | exit |
|---|---|---|
| calc_element bone translation +50 (`s4[12] = trans[0] + 50.0`) | 5658 / 6480 calls | 1 |
| skeleton_bounds writes zeros | 3863 / 3863 calls | 1 |
| calc_element skipped (returns Done at once) | 5539 / 6528 calls | 1 |
Unplanted baseline (2 saves, 6531 + 3888 calls): 0 mismatches.

## Checks
- `tools/unity.sh check`: compile ok.
- `tools/unity.sh test EditMode "Fire|FireRuntime|FireCatalogue"`: 83 total, 83 passed, 0 failed (incl. 7 new).
- `tools/native.sh clippy`: exit 0. `tools/native.sh test`: exit 0, 0 skipped (battle A/B passed, 142 s test = the A/B).
- privacy check clean. Evidence logs in .scratch/test-gaps/.
