// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B39, first-person-turn): C ABI of `crate::heading`.
//
// Header block: native/include/ffx_unity_heading.h.

//! The player turned, standing, to a heading FFXU asks for.
use super::with_game;
use crate::game::Game;

/// Asks for the player's direction `radians` (the game's, as `Ch_SetDir` takes it) while `on` is non-zero, or
/// for none. The game thread writes it at its next boundaries while the player stands with the control
/// (`crate::heading`). Returns 1.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_set_player_heading(g: *mut Game, on: i32, radians: f32) -> i32 {
    unsafe {
        with_game(g, |_| {
            crate::heading::ask((on != 0).then_some(radians));
            1
        })
    }
}

/// Copies four `u32`s into `out` (`cap` at least 4): the writes so far, the last boundary's reason for none
/// (0 wrote), and the player's facing and direction then (`f32` bits). Returns 4, or 0.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_player_heading_state(g: *mut Game, out: *mut u32, cap: u32) -> i32 {
    if out.is_null() || cap < 4 {
        return 0;
    }
    unsafe {
        with_game(g, |_| {
            let s = crate::heading::state();
            // SAFETY: the caller passes at least `cap` writable u32s.
            std::ptr::copy_nonoverlapping(s.as_ptr(), out, 4);
            4
        })
    }
}
