# B288 sensor-forward-test: a Rust test of `sensor::read()`'s forwarder

Lane B281 `always-sensor` (landed 6c7029141; review `.scratch/landed/always-sensor/REVIEW.md`, follow-up b) added
`native/ffx-unity-core/src/sensor.rs`:

- `set_always_sensor(on)` / `always_sensor()`: a process-wide `AtomicBool`, default false.
- `read(source, update)`: calls `read_with_always_sensor(source, update, always_sensor())`.

The tests cover `read_with_always_sensor` directly, but nothing checks that `read()` forwards the global setting.

## Do

1. Add a test in `sensor.rs`'s test module: with the setting off, `read()` equals
   `read_with_always_sensor(.., false)`; with it on, it equals `read_with_always_sensor(.., true)` and differs from
   off for a fiend target (reuse the fixture from `always_sensor_reveals_fiend_without_sensor_holder_and_never_mutates_memory`).
   Restore the global to false at the end even if the test fails (a drop guard), so other tests aren't affected.
2. The global is shared by parallel tests: if any other test reads it, make the new test safe (serialise with a
   test-only mutex used by every test that touches the global, or read through `read_with_always_sensor` in the
   others). Don't change runtime behaviour.
3. Mutation check: change `read()` to pass `false` and confirm the new test fails; put it back.

## Checks

- `tools/native.sh clippy`; `tools/native.sh test` (run it twice to show no flakiness).
- No Unity, players or pictures needed.

## Report

`.scratch/sensor-forward-test/REPORT.md`: line 1 `ready <sha>` or `blocked <sha>`; the test, the mutation result,
the two test runs. Commit it with `git add -f` last, and stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- Work only in this worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- Never `pgrep -f`, `pkill -f` or `killall`; stop only PIDs you started. Batch tool calls; never poll in short loops.
- No images. Nothing derived from the game in git. `upstream/`, ffx-rust and the game folder are read-only.
- Before each commit: `git add`, `python3 -I tools/check-privacy.py`, commit with no attribution.
- If `ffxu-dev` moves, merge it, keeping both sides of a conflict.
