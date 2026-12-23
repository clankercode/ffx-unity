//! Lane B601 (mp-save-borrow): the C ABI of `crate::save_borrow`.
use std::ffi::c_char;

use crate::abi::{with_game, write_text};
use crate::game::Game;
use crate::save_borrow;

/// Whose save the live block is: 0 the player's own, 1 borrowed (every save writer is refused).
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_save_borrow_state(g: *mut Game) -> i32 {
    unsafe { with_game(g, |_| i32::from(save_borrow::borrowed())) }
}

/// What happened since the last call, as a UTF-8 JSON array (`docs/multiplayer-save-borrow.md`). 0 when nothing
/// did, the text's length, or -2 when the buffer is too small (the events are kept).
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_take_save_borrow_events(g: *mut Game, text: *mut c_char, capacity: u32) -> i32 {
    unsafe {
        with_game(g, |_| {
            save_borrow::take_events(|events| {
                if text.is_null() || capacity as usize <= events.len() {
                    return (false, -2);
                }
                (true, write_text(text, capacity, events))
            })
            .unwrap_or(0)
        })
    }
}
