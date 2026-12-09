// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B28, battle-polish): the C ABI of `crate::overdrive`.
//
// Header block: native/include/ffx_unity_battle.h.

//! The Overdrive mini-game's window of the newest update.
use super::with_game;
use crate::game::Game;

/// Copies the newest update's Overdrive window ("FXOD" v3, 208 bytes) into
/// `out` (`cap` bytes at least 208). Returns 208, or 0 without a game or room.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_battle_overdrive(g: *mut Game, out: *mut u8, cap: u32) -> i32 {
    if out.is_null() || (cap as usize) < crate::overdrive::BYTES {
        return 0;
    }
    unsafe {
        with_game(g, |_| {
            let b = crate::overdrive::encode(&crate::overdrive::window());
            // SAFETY: the caller passes at least `cap` writable bytes.
            std::ptr::copy_nonoverlapping(b.as_ptr(), out, b.len());
            i32::try_from(b.len()).unwrap_or(0)
        })
    }
}
