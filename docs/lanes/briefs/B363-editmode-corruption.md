# B363 editmode-corruption: the full EditMode run crashes or corrupts memory since build 184

Release 185 (HEAD after 1d3fa4b3c) can't pass its EditMode gate. Four full runs (`tools/unity.sh test EditMode`)
on the same sources:

1. Release 185 try 1: the run hung for an hour (a pad binding row: `GameInput.Index` shifted a -1 right forever),
   then Unity segfaulted in its audio thread. Log: `.scratch/release-185.log` is now try 3's; try 1's notes are in
   `.scratch/hang-full.log` (a later full run).
2. `.scratch/hang-full.log`: 2 failures, both `UiWarmGlyphsTests` (`AMenuOpenedBeforeTheSlicesFinishWarmsTheRestAtOnce`,
   `BootAndLanguageGlyphWarmUpSpreadsAcrossMultipleUpdates`), IndexOutOfRange at `GameInput.ControlOf` reading
   `table[-1]`: a negative action reached the Controls page's binding rows, whose `Row.Source` is set only from the
   static readonly arrays `GameInput.KeyActions` / `PadActions` (all positive). Both tests failed, so the bad value
   stayed between tests: a static array overwritten in memory is the lead.
3. With the guard 1d3fa4b3c (out-of-range actions read as unbound): 4126 passed, 0 failed.
4. Release 185 try 3 (`.scratch/release-185.log`): Unity stopped with SIGABRT after 1:43, last test
   `TutorialMachinesTests.ArenaPageStagesTutorialConsoleScreensInBothLooksWithZeroIdleAllocAndNoLeaks`, no managed
   error.

A bisect by test order (`.scratch/bisect-uiwarm.sh`, all 246 earlier fixtures then UiWarmGlyphs) passed 3841/3841: not
an order bug. Build 184 (d30071145) passed. Since then 17 native files changed (+3.9k lines): `input_timing.rs`,
`platform.rs`, `cutscene_skip.rs` ("rebase pad handler addresses against image base"), `speed_up.rs`, `buses.rs`,
`cheats.rs`, `msg_skip.rs`, `stretch.rs` (lanes B344 cutscene-skip-fast, B359 hold-repeat, B356 esc-music, B351
sins-speed, B355 airship-unlocks). Lead hypothesis: an EditMode test reaches native code that writes to game addresses
(hooks, pacers, patched bytes) or out of a buffer while no game is loaded, so it writes into the editor's own memory.

## Do

1. Find the writer. Ideas: list every EditMode test that calls into the plug-in and which native entry points it
   reaches; check every native write path added since d30071145 for a "game loaded / image base known" guard and
   buffer bounds; run the native tests under Miri or ASan where they apply (`tools/native.sh`); make the corruption
   show at once (for example a debug check of `KeyActions`/`PadActions` contents after every test via a
   `[TearDown]`-level hook in a scratch commit, or an `mprotect`'d canary) and run the suspect fixtures in a loop.
2. Fix the class: every native path that writes to game memory or a hook refuses (and logs once) when the game is not
   running, with a native test per path. Add an EditMode guard test that fails if any test leaves the static action
   tables changed.
3. Prove it: 3 full EditMode runs in a row pass (`tools/unity.sh test EditMode`, ~20 min each, they queue on the shared
   Unity lock: start each in the background and wait on its PID; never `pgrep -f`).
4. Report the writer (file, line, how it got called in EditMode), the fix, and the three runs' counts.

## Checks

- `tools/native.sh clippy`; `tools/native.sh test linux`; `tools/unity.sh check`; 3 full EditMode runs as above.
- No live player run needed unless the fix changes in-game behaviour; if it does, one x-boss run through
  `tools/xleft.sh --host x-boss` on a developer save, and `tools/xleft.sh --host x-left sweep 7 15 27` exact.

## Not this lane

- Unity's own GTK warnings in headless runs; the release scripts.
