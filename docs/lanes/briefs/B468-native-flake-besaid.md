# B468 native-flake-besaid: the Besaid devsave native test fails only in the full run

This came from release 214. Tries 2 and 3 both hit it.

## What is known

- `abi::core::tests::headless_real_clock_and_besaid_devsave` is in `native/ffx-unity-core/src/abi/core/tests.rs`,
  near line 316.
  - In the full `tools/native.sh test` run, it fails in under 10 s with
    `Besaid did not pack a save: -1`. That message comes from the `take_pack()` match after
    `ffxu_request_save_pack` (line ~416).
  - Run alone, it passes in about 66 s (three runs, three passes).
  - The failure is the same on every full run. Treat it as a test-isolation bug, not a random one.
- Other tests in the same file also call `ffxu_request_save_pack` / `ffxu_take_save_pack` (lines ~386-443), and
  other test files may drive a game too.
  - A pack result or a pack request left over from another test, or global state shared through the plug-in's
    statics, is the likely cause.
  - Getting `-1` this early suggests the test reads a stale "refused" result rather than its own.
- Since 1cb59c446, `tools/release.sh` reruns failed native tests alone once and logs a passing rerun in
  `.scratch/release-NNN/flakes.txt`. So releases go on, but the full run still fails.

## Do

1. Reproduce it: run the full `tools/native.sh test` and confirm it fails. Then narrow it down to the test (or
   tests) that must run before it for it to fail. `cargo test -- --test-threads=1`, and running pairs, help here.
2. Find the shared state and fix the class of bug, not only this test.
   - The pack request/result must belong to one game, or be cleared when a game is made or dropped.
   - Alternatively, tests that drive a real game must be serialized with the crate's existing test lock, if it has
     one (look in `crate::test_support`).
   - Prefer a product-side fix if the stale state could also reach a real player, e.g. a pack result kept across a
     game restart.
3. Add a test that fails before the fix: run the interfering sequence in one test, or assert the pack slot is empty
   for a fresh game.

## Checks

- `tools/native.sh clippy`.
- The full `tools/native.sh test` run, green **three times in a row**. Write each run's `test result` line in the
  report.
- No Unity changes are expected. If you touch C# or the plug-in ABI, also run `tools/unity.sh check` and
  `tools/unity.sh test EditMode "SaveAnywhere|LoadAnywhere|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`.

## Not this lane

- Changing release.sh's rerun rule.
