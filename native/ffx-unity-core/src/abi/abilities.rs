// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B152, abilities-page): the C ABI of `crate::abilities`.
//
// Header block: native/include/ffx_unity_abilities.h.

use super::with_game;
use crate::game::Game;

/// Copies the newest update's Abilities page record ("FXAB") into `out` (`cap`
/// at least its size) and returns the size while the page is open, or 0
/// without a game, without enough room, or while the page is shut.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_abilities_state(g: *mut Game, out: *mut u8, cap: u32) -> i32 {
    if out.is_null() || (cap as usize) < crate::abilities::BYTES {
        return 0;
    }
    unsafe {
        with_game(g, |_| {
            if !crate::abilities::is_open() {
                return 0;
            }
            let encoded = crate::abilities::encoded();
            if u16::from_le_bytes([encoded[12], encoded[13]]) & crate::abilities::FLAG_OPEN == 0 {
                return 0;
            }
            // SAFETY: the caller passes at least `cap` writable bytes.
            std::ptr::copy_nonoverlapping(encoded.as_ptr(), out, encoded.len());
            i32::try_from(encoded.len()).unwrap_or(0)
        })
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::ptr;

    #[test]
    fn abi_rejects_null_game_null_buffer_and_short_cap() {
        let mut buf = [0u8; crate::abilities::BYTES];
        let mut short = [0u8; 64];
        let cap = u32::try_from(buf.len()).unwrap();
        unsafe {
            assert_eq!(ffxu_abilities_state(ptr::null_mut(), buf.as_mut_ptr(), cap), 0);
            assert_eq!(ffxu_abilities_state(ptr::null_mut(), ptr::null_mut(), cap), 0);
            assert_eq!(ffxu_abilities_state(ptr::null_mut(), short.as_mut_ptr(), 64), 0);
        }
    }
}
