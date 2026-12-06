// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B117, formation): the C ABI of `crate::formation`.
//
// Header block: native/include/ffx_unity_formation.h.

use super::with_game;
use crate::game::Game;

/// Copies the newest update's Formation state record ("FXFM", 192 bytes) into
/// `out` (`cap` at least 192) and returns 192 while Formation is open, or 0
/// without a game, without enough room, or while Formation is closed.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_formation_state(g: *mut Game, out: *mut u8, cap: u32) -> i32 {
    if out.is_null() || (cap as usize) < crate::formation::BYTES {
        return 0;
    }
    unsafe {
        with_game(g, |_| {
            if !crate::formation::is_open() {
                return 0;
            }
            let s = crate::formation::state();
            if (s.flags & crate::formation::FLAG_OPEN) == 0 {
                return 0;
            }
            let encoded = crate::formation::encode(&s);
            // SAFETY: the caller passes at least `cap` writable bytes.
            std::ptr::copy_nonoverlapping(encoded.as_ptr(), out, encoded.len());
            i32::try_from(encoded.len()).unwrap_or(0)
        })
    }
}
