// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B154, blitz-ui): the C ABI of `crate::blitz`.
//
// Header block: native/include/ffx_unity_blitz.h.

use super::with_game;
use crate::game::Game;

/// Copies the newest update's blitzball match record ("FXBZ", 384 bytes) into
/// `out` (`cap` at least 384) and returns 384 while a match runs, or 0 without
/// a game, without enough room, or while no match runs.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_blitz_state(g: *mut Game, out: *mut u8, cap: u32) -> i32 {
    if out.is_null() || (cap as usize) < crate::blitz::BYTES {
        return 0;
    }
    unsafe {
        with_game(g, |_| {
            if !crate::blitz::is_active() {
                return 0;
            }
            let s = crate::blitz::state();
            if (s.flags & crate::blitz::FLAG_ACTIVE) == 0 {
                return 0;
            }
            let encoded = crate::blitz::encode(&s);
            // SAFETY: the caller passes at least `cap` writable bytes.
            std::ptr::copy_nonoverlapping(encoded.as_ptr(), out, encoded.len());
            i32::try_from(encoded.len()).unwrap_or(0)
        })
    }
}
