land
reviewed head 395a819c3 (ffxu-dev merged on top: 8bf7d0470, brief B303 only)

# B288 sensor-forward-test: review (Opus, medium)

## Findings

1. **The test proves what the brief asks.** `read_forwards_the_always_sensor_setting` compares `super::read()`
   with `read_with_always_sensor(.., false)` and `(.., true)`, on the fiend fixture (Garuda, nobody holds Sensor).
   It asserts the two results differ (show_info/help, HP 1400/1800 against 0/0). It then turns the setting off
   again, checking that the setting is read at each call and that memory is unchanged. My own mutation
   (`read()` passes `false`, `review/mutation-false.diff`) fails with exit 101 at `sensor.rs:983`,
   "setting on: the always-on read" (`review/mutation-false.log`). The file was restored byte for byte (`cmp`),
   and `git status` is clean. The lane's second mutant (`true`) fails at :978, per its own log; I did not rerun it.
2. **No runtime change.** `always_sensor_test_lock` and its static are `#[cfg(test)]`. The guard, the fixture
   and both tests are in `mod tests`. The edit to `abi/core/tests.rs` is in a `#[cfg(test)] mod tests` file.
   `read()`, `set_always_sensor` and the ABI are untouched.
3. **Isolation.** `AlwaysSensorSetting::drop` runs `set_always_sensor(false)` before its `_lock` field drops,
   so the reset happens under the lock, and the lock is still released if the test panics (unwind runs Drop).
   Poisoning is handled (`into_inner`). Every place that touches the global:
   - `sensor::tests::read_forwards_the_always_sensor_setting`: takes the lock (guard).
   - `sensor::tests::always_sensor_setting_guard_puts_the_setting_back`: takes the lock (guard, then lock again).
   - `abi::core::tests::c_header_calls_the_library` (`smoke.c` lines 27-31 toggle it via the ABI): takes the lock.
   - The other sensor tests use `read_with_always_sensor` or the module's fixed-off `read` helper, never the
     global.
   - Runtime reader `sensor::observe` → `read(&arena)`: no unit test in this binary drives a game core into it,
     and `ffxu_battle_sensor` / `sensor::state()` have no test callers. Tests under `tests/` are separate
     binaries (separate processes), so they don't share the static.
4. **Report claims match.** Both mutation logs say exit 101 at :983 and :978. In test-1.log and test-2.log every
   "test result" line adds up to 672 passed / 0 failed / 4 ignored. The pair run shows 2000 runs with 0 failures
   when locked, and 271 failures when unlocked (`mutation-and-pair.out`). The unlocked sample fails at
   `smoke.c` code 33, as expected.

## Nits (not fixed, no action needed)

- If `smoke.c` fails between turning the setting on and off (codes 34/35), it leaves the setting on, because
  that test has the lock but no reset guard. That only happens when that test is already failing, and every
  test that depends on the setting sets it first, so it doesn't cascade.

## Fixes

None needed. The only commits are the merge of `ffxu-dev` (8bf7d0470) and this review.

## Checks (this review, worktree at 395a819c3)

- `tools/native.sh clippy`: exit 0 (`review/clippy.log`).
- `tools/native.sh test linux -p ffx-unity-core sensor`: 16 passed, 0 failed, exit 0 (`review/test.log`).
- Mutation `read()` → `false`: 15 passed, 1 failed (the new test), exit 101; restored.
- Full suite not rerun (the lane ran it twice; the lead's post-land runs it).

## Follow-ups

None.
