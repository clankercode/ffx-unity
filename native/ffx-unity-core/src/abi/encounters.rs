// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B614, mp-encounters): the C ABI of `crate::encounter_gate`.
//
// Header block: native/include/ffx_unity_core.h.

//! Random battles as a mod may steer them.
use super::with_game;
use crate::encounter_gate::{self, Status};
use crate::game::Game;

/// What the frontend wants of the random battles from now on (`flags`: 1 none, 2 hold those that come, 0 the game's own
/// way); it holds for 10 s after it was last said. Always 1: taking a wish back needs no game.
#[unsafe(no_mangle)]
pub extern "C" fn ffxu_encounters_want(_: *mut Game, flags: u32) -> i32 {
    encounter_gate::want(flags);
    1
}

/// Whether a step can lead to a random battle, and who says no. 1 when written, 0 without a running game or for a
/// null `out`.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_encounters_status(g: *mut Game, out: *mut Status) -> i32 {
    if out.is_null() {
        return 0;
    }
    unsafe {
        with_game(g, |g| {
            let Some(shared) = g.shared() else { return 0 };
            out.write(encounter_gate::status(shared.arena()));
            1
        })
    }
}
