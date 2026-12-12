// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B163, small-fixes): the C ABI of `crate::minigame`.
//
// Header block: native/include/ffx_unity_core.h.

//! Whether one of the game's timed mini-games runs in the newest update.
use super::with_game;
use crate::game::Game;

/// The newest update's mini-game: the reason in the low byte (0 none, 1 a raw-pad loop, 2 an Overdrive window,
/// 3 a booster map, 4 a booster magic, 5 a game clock, 6 a blitzball match, 7 a challenge loop, 8 a patrol, 9 the
/// Bevelle conveyor, 10 the lightning dodge), the controller in bits 8..15 and the worker in bits 16..31 for 1, 5, 7, 8, 9
/// and 10.
/// 0 without a game.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_minigame_state(g: *mut Game) -> u32 {
    unsafe { with_game(g, |_| crate::minigame::state()) }
}
