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

// Lane B167: the wire record is the 384 bytes `ffx_unity_blitz.h` and `BlitzState.WireBytes` (C#) read.
const _: () = assert!(crate::blitz::BYTES == 384);

#[cfg(test)]
mod tests {
    use super::ffxu_blitz_state;
    use crate::blitz::{encode, BlitzState, BYTES};

    #[test]
    fn the_wire_record_is_384_bytes() {
        assert_eq!(BYTES, 384);
        assert_eq!(std::mem::size_of::<[u8; BYTES]>(), 384);
        let b = encode(&BlitzState::default());
        assert_eq!(std::mem::size_of_val(&b), 384);
        // the record says its own size, as the C# decoder checks it
        assert_eq!(usize::from(u16::from_le_bytes([b[6], b[7]])), std::mem::size_of_val(&b));
        // the last field (the stat rows, i16[4][16] at 256) ends at the record's end
        assert_eq!(256 + std::mem::size_of::<[[i16; 16]; 4]>(), BYTES);
    }

    #[test]
    fn a_short_buffer_is_refused() {
        let mut out = [0u8; BYTES];
        let cap = u32::try_from(BYTES - 1).unwrap_or(0);
        // SAFETY: a null game is accepted; `out` has `cap` writable bytes.
        let n = unsafe { ffxu_blitz_state(std::ptr::null_mut(), out.as_mut_ptr(), cap) };
        assert_eq!(n, 0);
    }
}
