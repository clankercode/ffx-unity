// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B150, party-picker): the C ABI of `crate::party_picker`.
//
// Header block: native/include/ffx_unity_party_picker.h.

use super::with_game;
use crate::game::Game;

/// Copies the newest update's character-select record ("FXPP", 96 bytes) into `out` (`cap` at least 96) and returns
/// 96 while one is up (or the main menu shows its rows: mode 0 with rows, for a front end to load their models
/// early), or 0 without a game, without enough room, or while none is up.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_party_picker_state(g: *mut Game, out: *mut u8, cap: u32) -> i32 {
    if out.is_null() || (cap as usize) < crate::party_picker::BYTES {
        return 0;
    }
    unsafe {
        with_game(g, |_| {
            if !crate::party_picker::is_open() {
                return 0;
            }
            let s = crate::party_picker::state();
            if s.mode == crate::party_picker::MODE_NONE && s.rows == 0 {
                return 0;
            }
            let encoded = crate::party_picker::encode(&s);
            // SAFETY: the caller passes at least `cap` writable bytes.
            std::ptr::copy_nonoverlapping(encoded.as_ptr(), out, encoded.len());
            i32::try_from(encoded.len()).unwrap_or(0)
        })
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn abi_rejects_null_game_null_buffer_and_short_cap() {
        let mut buf = [0u8; crate::party_picker::BYTES];
        // SAFETY: passing null handle / null out / short cap are explicitly guarded by the C ABI.
        unsafe {
            assert_eq!(ffxu_party_picker_state(std::ptr::null_mut(), buf.as_mut_ptr(), buf.len() as u32), 0);
            assert_eq!(ffxu_party_picker_state(std::ptr::null_mut(), std::ptr::null_mut(), crate::party_picker::BYTES as u32), 0);
            assert_eq!(ffxu_party_picker_state(std::ptr::null_mut(), buf.as_mut_ptr(), (crate::party_picker::BYTES - 1) as u32), 0);
        }
    }
}
