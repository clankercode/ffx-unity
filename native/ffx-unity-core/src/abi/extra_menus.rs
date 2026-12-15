// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B196, aeon-tutorial): the C ABI of `crate::extra_menus`.
//
// Header block: native/include/ffx_unity_extra_menus.h.

use super::with_game;
use crate::game::Game;

/// Copies the newest update's record ("FXXM") into `out` (`cap` at least its
/// size) and returns the size while the aeon, customise or another unnamed
/// menu slot is open, or 0 without a game, without enough room, or shut.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_extra_menus_state(g: *mut Game, out: *mut u8, cap: u32) -> i32 {
    if out.is_null() || (cap as usize) < crate::extra_menus::BYTES {
        return 0;
    }
    unsafe {
        with_game(g, |_| {
            if !crate::extra_menus::is_open() {
                return 0;
            }
            let encoded = crate::extra_menus::encoded();
            if u16::from_le_bytes([encoded[12], encoded[13]]) & crate::extra_menus::FLAG_OPEN == 0 {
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
        assert_eq!(crate::extra_menus::BYTES, 3300);
        let mut buf = [0u8; crate::extra_menus::BYTES];
        let mut short = [0u8; 64];
        let cap = u32::try_from(buf.len()).unwrap();
        unsafe {
            assert_eq!(ffxu_extra_menus_state(ptr::null_mut(), buf.as_mut_ptr(), cap), 0);
            assert_eq!(ffxu_extra_menus_state(ptr::null_mut(), ptr::null_mut(), cap), 0);
            assert_eq!(ffxu_extra_menus_state(ptr::null_mut(), short.as_mut_ptr(), 64), 0);
            assert_eq!(ffxu_extra_menus_state(ptr::null_mut(), buf.as_mut_ptr(), cap - 1), 0);
        }
    }
}
