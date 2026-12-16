ready c37d3e519

# B468 native-flake-besaid: report

## Cause (not shared state)

A move's answer comes before the game has moved. `DevSave(7)` is answered in the boundary
of the update that copies the save block. That state already says `map 0x46` (Besaid) but
still counts the title's frames (`event_frame` 54-62); the next update, the jump (0.5 s),
resets the event frame.

So the old wait (`map == 0x46 && event_frame > 30`) could pass one update early. The pack
job then ran at the start of the jump's update (`event_frame 0`, no field control) and the
game refused it: "Save here requires free control in the field." That is -1 from
`ffxu_take_save_pack`: `Besaid did not pack a save: -1`, release 214's signature.

No state is shared and no product code changed; the C# front end already waits for
availability 1.

## Fix

- `landed()` (`abi/core/tests.rs`): landed means `updates` past the answering update (or
  the request's own, plus one) and `event_frame` past the old scene's frames.
- Every native arrival wait after a move uses it: four sites in the library, `save_guard`,
  `battle_cameras`, `battle_view`, `fast_paths_battle_ab`, `fast_paths_verify`.
- Waits before a save pack also need `ffxu_save_availability == 1` (rule in
  `native/README.md`).

## The test that failed first

`abi::core::tests::headless_real_clock_and_besaid_devsave`, before the fix: the old wait
plus a boundary job that holds the answering boundary open (`red-1.log`).
Window state `map 0x46 frame 55 updates 63 avail 2`; old wait met; pack asked;
`Besaid did not pack a save: -1`. Now the same test asserts that window first.
Unit test: `a_move_lands_after_the_update_that_answered_it`.

Not reproduced naturally: none of 15 pre-fix runs, 6 with CPU burners (`repro-tried.txt`).

## Checks

- Build ok (all checks preceded the commit; same files).
- `tools/native.sh clippy`: ok.
- Full `tools/native.sh test`, three times in a row (19:17-19:39), each 27 result lines,
  1013 passed, 0 failed, 4 ignored. Core library line of each:
  1. `test result: ok. 913 passed; 0 failed; 2 ignored; 0 measured; 0 filtered out; finished in 67.71s`
  2. `test result: ok. 913 passed; 0 failed; 2 ignored; 0 measured; 0 filtered out; finished in 67.00s`
  3. `test result: ok. 913 passed; 0 failed; 2 ignored; 0 measured; 0 filtered out; finished in 68.21s`
- Not run: Unity checks (no C# or ABI change).

## Left in `.scratch/` (176 KB)

`red-1.log`, `repro-tried.txt`, `final-results.txt`, `final-build.log`, `final-clippy.log`,
`full-native.sh`, `lib-run.sh`, `loop-lib.sh`, `burn-wrap.sh`, `final.sh`.
