// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B98, msg-skip): C ABI for fast unvoiced message dismiss.
//
// Header block: native/include/ffx_unity_msg_skip.h.

use crate::game::Game;

/// Sets fast message skip on (1, default: Fast 1/10 with 0.15 s floor) or off
/// (0, Classic: the game's own lock). Safe with NULL `g`.
#[unsafe(no_mangle)]
pub extern "C" fn ffxu_set_message_skip(_: *mut Game, fast: i32) {
    crate::msg_skip::set_fast_enabled(fast != 0);
}

/// Review B294: FFXU's cutscene skip runs (1) or not (0). While it runs a voiced line's end is never held above ×1,
/// so the skip is as fast as before B294. Safe with NULL `g`.
#[unsafe(no_mangle)]
pub extern "C" fn ffxu_set_cutscene_skip_active(_: *mut Game, active: i32) {
    crate::msg_skip::set_cutscene_skip_active(active != 0);
}

/// Lane B307 + B311: voiced line's ×1 duration in ms (capped at 4000) for window `window` (`0..7`), or `-1`
/// if unvoiced/inactive and `0` if its voice has not ended yet. When `closed == 0`, reads only the active slot
/// (`-1` if inactive). When `closed != 0`, reads the outgoing closed/turned slot for `window` (cleared on room
/// change and save load). Safe with NULL `g`.
#[unsafe(no_mangle)]
pub extern "C" fn ffxu_message_voice_x1_ms(_: *mut Game, window: u32, closed: i32) -> i32 {
    crate::msg_skip::voice_x1_ms(window, closed != 0)
}
