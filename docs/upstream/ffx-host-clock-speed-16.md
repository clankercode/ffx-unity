# `ffx-host-clock-speed-16.patch`: the real clock takes game speeds up to ×16

**Status:** carried (lane B318 speed-16x, 2026-12-14). It applies to the pinned `upstream/ffx-rust` revision
`0bdfabe`, after every other carried patch, and touches two lines of code and two of documentation.

## What it changes

- `crates/ffx-host/src/clock.rs`: `clock::SPEEDS`, the range `Clock::set_speed` clamps a speed to, from `0.25..=8.0`
  to `0.25..=16.0`.
- `docs/host.md`: the two lines that state the range (the `--speed X` option and "Game speed").

## Why it is carried

The owner asked for ×12 and ×16 beside the other game speeds (Settings › Game's buttons and the `[` `]` keys,
2026-12-14). FFXU's `Game::set_speed` (`native/ffx-unity-core/src/game.rs`) clamps to `ffx_host::clock::SPEEDS` and
then calls `Clock::set_speed`, which clamps to the same constant again, so the top speed cannot be raised from FFXU's
side. In ffx-rust the range is read in one place only, `Clock::set_speed` (the line below its definition); no other
module of the host and no other crate uses it.

The behaviour at every speed up to ×8 is the same as before: the constant is a range and nothing below its old end
moved.

## What follows it in FFXU

`native/ffx-unity-core/src/stretch.rs` `RATES` (the rates the mix's time-stretch takes) is FFXU's own copy of the
range, raised to 16 in the same lane. Two native tests fail while the three disagree:
`set_speed_keeps_16_and_clamps_what_is_above_it` (`game.rs`, `set_speed(16)` is 16 and `set_speed(20)` is 16) and
`the_rates_go_up_to_the_clocks_top_speed` (`stretch.rs`).

## The rest of the host at ×12 and ×16

- The frame limiter sleeps the game's milliseconds over the speed, truncated to whole milliseconds: 2 ms at ×8 and
  1 ms from ×8 up to ×32, so nothing new happens at ×12 and ×16 there.
- Game time is the host's time since the clock's anchor times the speed; a change re-anchors it. No fixed-point or
  integer part depends on the speed.
- The virtual clock (the tests', the replays', lockstep) has no speed and ignores the setting, so ffx-rust's own
  tests do not change.

What ×16 reaches in the field is in the lane's report (`.scratch/speed-16x/REPORT.md` in the lane's worktree).

## Dropping it

Once upstream's range covers what FFXU offers (or the top speed goes back to ×8), remove the patch's line from
`docs/upstream/carried-patches.txt`, lower `stretch.rs` `RATES` to match, and run `tools/native.sh clippy`,
`tools/native.sh test linux` and `tools/native.sh build linux`.
