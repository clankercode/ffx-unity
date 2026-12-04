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
`g_FrameLimiterLast`, the app's paused time (`app +0x28`) and the play-time
stamp, so the updates after a park or a step run one frame each, nothing
catches up, and the park counts as play time. A voice-synced cut scene still
catches up with its voice, which kept playing. With the patch it would not
catch up but trail its voice instead (the held clock also stops the cut-scene
sync clock), unless FMOD is held too.

After applying in a separate ffx-rust checkout, run
`cargo test -p ffx-host --lib held_real_clock_is_constant_for_all_readers`.

A glow-order field sampled on entry and stored on ffx-host's captured VFX frame would remove Unity's FXDR sidecar.
See [per-draw primitive topology](ffx-host-vfx-draw-topology.md) for a related
capture improvement that would remove the local pre-capture scan.

A movie above 1× waits on its game-side VP8 decode, which FFXU never draws: see
[the movie decode wait](ffx-host-movie-decode-wait.md) for the trace and a suggested option to skip it.
