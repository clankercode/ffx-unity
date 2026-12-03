# Proposed ffx-host change: hold the real clock

`ffx-host-hold-clock.patch` applies to the pinned ffx-rust revision. Parking the
Unity observer at a frame boundary already stops updates, but subtracting the
hold duration with `Clock::skip` only on release allows live timer readers to
observe advancing time and then a backward jump. `set_skipped` also resets a
counter used only by virtual vsync, not the real vsync thread. The patch holds
and re-anchors the real clock under its existing mutex without changing
`is_real()`, worker scheduling, or the configured speed. With that seam, Unity
can park after publishing the boundary snapshot and release exactly one update
per step permit. Unity must still independently hold or silence audio and wake
the boundary on shutdown; freezing the clock does not park the FMOD feeder or
loader. No change has been applied to the submodule.

Without the patch (what `native/` does today, `game.rs` `discount_hold`): the
clock keeps running through a park, as in the original's own Esc menu, and on
release the parked time is taken out of the game's pacing instead,
`g_FrameLimiterLast` and the app's paused time (`app +0x28`), so the updates
after a park or a step run one frame each and nothing catches up. A voice-synced
cut scene still catches up with its voice, which kept playing; the patch would
not change that unless FMOD is held too.

After applying in a separate ffx-rust checkout, run
`cargo test -p ffx-host --lib held_real_clock_is_constant_for_all_readers`.
