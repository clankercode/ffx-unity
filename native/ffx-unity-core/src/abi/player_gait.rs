// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B599, mp-field-read): the C ABI of `crate::player_gait`.
//
// Header block: native/include/ffx_unity_player_gait.h.

//! The player character's own motion speed (`crate::player_gait`). Returns 1 and writes it to `out`, else 0 (`out`
//! is left alone).
use super::with_game;
use crate::game::Game;

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_player_gait(g: *mut Game, out: *mut f32) -> u32 {
    if out.is_null() {
        return 0;
    }
    unsafe {
        with_game(g, |g| match g.shared().and_then(|shared| crate::player_gait::read(shared.arena())) {
            Some(v) => {
                // SAFETY: the caller passes a writable float.
                out.write(v);
                1
            }
            None => 0,
        })
    }
}
