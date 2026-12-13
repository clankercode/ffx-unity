ready 528971d99

# B288 sensor-forward-test: report

## What was built

Test code only: `native/ffx-unity-core/src/sensor.rs`, `src/abi/core/tests.rs`. Runtime behaviour is unchanged.

- `sensor::tests::read_forwards_the_always_sensor_setting`, on the fiend test's fixture (now
  `always_sensor_fixture()`: nobody holds Sensor, the aim is at Garuda). Setting off: `read()` equals
  `read_with_always_sensor(.., false)`. On: it equals `read_with_always_sensor(.., true)` and differs from off
  (info and help shown, HP 1400/1800 against nothing). Off again: the plain read. Game memory is unchanged.
- `AlwaysSensorSetting`: a drop guard that holds the test lock and puts the setting back to off, pass or fail.
- `always_sensor_test_lock()`: a `#[cfg(test)]` mutex for the tests that set the global. The only other test in
  the binary that writes it is `abi::core::tests::c_header_calls_the_library` (its C smoke toggles the setting),
  which now takes the lock too. The other sensor tests read through `read_with_always_sensor` and never touch
  the global.
- `always_sensor_setting_guard_puts_the_setting_back`: the guard leaves the setting off.

## Mutation (at this commit; `logs/mutation-final-read-{false,true}.log`, `.diff`)

- `read()` passing `false`: the new test fails (exit 101) at `sensor.rs:983`, "setting on: the always-on read".
- Passing `true` (extra mutant): fails (exit 101) at `sensor.rs:978`, "setting off: the plain read".
- Both put back; `git status` clean afterwards.

## Commands and results

- `tools/native.sh clippy`: exit 0 at 1103ee767, f8193f600 and 528971d99.
- `tools/native.sh test`, twice at f8193f600 (one `ffxu-dev` merge earlier): 672 passed, 0 failed, 4 ignored
  each. Twice at 1103ee767: 671 passed, 0 failed, 4 ignored each. The lane's three tests pass in all four.
- `tools/native.sh test linux -p ffx-unity-core --lib sensor::tests`: 16 passed, 0 failed (once at 1103ee767,
  twice at f8193f600, once at 528971d99).
- The lock is needed. Forwarder test and C smoke test together, 2000 runs: 0 failed with the lock; 271 failed
  with the smoke test's lock line removed (`logs/pair-unlocked-sample.txt`). Measured at 620829ae9; that test
  code is unchanged since.
- `python3 -I tools/check-privacy.py`: clean before every commit.

## Not verified

- The full suite was not run at 528971d99 itself; that merge adds only upstream's blitz tech-copy code, which
  touches none of this lane's files.
- `ffxu-dev` moved once more after it (f4cf9b2d7, a brief only); a trial merge into the tip is clean.
- `checks2.sh`, `checks3.sh`: stopped before their last, optional step.

## For the next lane

- A test that sets `ALWAYS_SENSOR` holds `always_sensor_test_lock()`; the `AlwaysSensorSetting` guard gives
  that and the reset.
- Left in `.scratch/sensor-forward-test/`: `PROMPT.md`, `STATE.md`, `REPORT.md`, the check scripts and the
  cited logs.
