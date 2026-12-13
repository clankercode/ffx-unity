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
