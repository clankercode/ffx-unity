# B367 alloc-flake: MessageViewBare's zero-allocation check fails once in a while with 1440 B

Seen once in a full EditMode run after B361 landed (run `.scratch/unity-EditMode.f7n1S272.xml`, rerun 270/270):
`MessageViewBareTests.AMessageLineIsTheSameInBothLooksThroughF7` (`Tests/EditMode/BlitzTests.cs:1187`) failed with
"Remastered: 240 frames with the line up, Expected: 0, But was: 1440". B363 (EditMode memory corruption) ruled out
its own cause for this run (it never ran ResumeControlTests); see `.scratch/landed/editmode-corruption/REPORT.md`.

## What is known

- `AllocCounter.TotalBytes()` in the editor reads `GC.GetAllocatedBytesForCurrentThread` (this thread only), so
  something on the test's own thread allocated 1440 B inside the 240 `view.Tick` calls, once, after 4 warm frames.
- 1440 B is one allocation or a few, not 6 B every frame: likely a one-time lazy path (a cache filled on first
  need, a collection growing past its capacity, a string built when a timer or counter crosses a value, a static
  set up by an earlier test, or work keyed on real time rather than the `seconds` passed in).
- 48 tests use `AllocCounter.Since`. Any of them can hit the same kind of cause.

## Do

1. Find the allocation. Run the test alone and inside the full `MessageView|Blitz|Subtitle` filter many times. Try
   with test orders shuffled, and with longer windows (2400 frames) to make it show. Record the stack on the first
   allocation: for example, a test-only hook in `MessageView.Tick` that logs which branch ran when the counter
   moves. Say in the report which line allocates and why it happened only sometimes, with evidence.
2. Fix the product code if `MessageView` allocates in a steady frame: no allocation per frame or on a time
   threshold. If the cause is the test (warm-up too short for a path that is legitimately one-time), make the
   warm-up cover it explicitly and say why that path is allowed once.
3. Fix the class: check the other `AllocCounter.Since` tests for the same pattern (warm-up shorter than a lazy
   path, wall-clock timing, state left by earlier tests) and fix those that share it. List the ones checked.
4. Tests that fail first where possible (for example a test that drives the lazy path on purpose).

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "MessageView|Blitz|Subtitle|Alloc"` 5 times in a row, all
  green. Then one full EditMode run (`tools/unity.sh test EditMode`) green.
- No player runs needed unless product code changed in a way a player would see; then a quick
  `tools/xleft.sh --host x-boss` smoke.

## Not this lane

- The look of messages, subtitles or blitzball; changing `AllocCounter`'s sources.
