// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B289, arena-ui): C ABI of `crate::arena_captures` and `crate::arena`.
//
// Header block: native/include/ffx_unity_arena.h.

use super::{Buf, with_game};
use crate::game::Game;

/// Copies the save's Monster Arena capture table ("FXAC" v1, 1684 bytes) into
/// `out` (`cap` >= 1684) and returns the byte count, or 0 without a game,
/// without a valid save, or with a short buffer.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_arena_captures(g: *mut Game, out: *mut u8, cap: u32) -> i32 {
    if out.is_null() || (cap as usize) < crate::arena_captures::BYTES {
        return 0;
    }
    unsafe {
        with_game(g, |_| {
            if !crate::arena_captures::is_valid() {
                return 0;
            }
            // SAFETY: caller provides at least `cap >= BYTES` writable bytes.
            let dst = std::slice::from_raw_parts_mut(out, crate::arena_captures::BYTES);
            let n = crate::arena_captures::copy_encoded(dst);
            i32::try_from(n).unwrap_or(0)
        })
    }
}

/// Copies the newest update's `sa_menu` / Monster Arena screen state ("FXAR"
/// v1) into a held buffer on `g` and returns 1 while slot `0xb` is open, or 0
/// without a game or while shut (`*out` is cleared).
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_arena_state(g: *mut Game, out: *mut Buf) -> i32 {
    // SAFETY: caller supplies a writable result pointer, or null.
    let Some(out) = (unsafe { out.as_mut() }) else {
        return 0;
    };
    *out = Buf::default();
    unsafe {
        with_game(g, |g| {
            if !crate::arena::is_open() {
                g.arena.clear();
                return 0;
            }
            if !crate::arena::copy_encoded(&mut g.arena) {
                return 0;
            }
            *out = Buf::from_slice(&g.arena);
            i32::from(!out.ptr.is_null())
        })
    }
}

/// Self-checks only (`--selftest-arena`): queues seeding Monster Arena unlock
/// flags and sample captures on the next update boundary. Refused outside
/// `--selftest-arena`.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_arena_seed_for_self_check(g: *mut Game, unlocked: i32) -> i32 {
    unsafe {
        with_game(g, |g| {
            i32::from(g.seed_arena_for_self_check(unlocked != 0))
        })
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::ptr;

    #[test]
    fn abi_rejects_null_and_short_buffers() {
        let mut buf = [0u8; crate::arena_captures::BYTES];
        let mut short = [0u8; 32];
        let mut out = Buf::default();
        let cap = u32::try_from(buf.len()).unwrap();
        unsafe {
            assert_eq!(ffxu_arena_captures(ptr::null_mut(), buf.as_mut_ptr(), cap), 0);
            assert_eq!(ffxu_arena_captures(ptr::null_mut(), ptr::null_mut(), cap), 0);
            assert_eq!(ffxu_arena_captures(ptr::null_mut(), short.as_mut_ptr(), 32), 0);
            assert_eq!(ffxu_arena_state(ptr::null_mut(), &mut out), 0);
            assert_eq!(ffxu_arena_state(ptr::null_mut(), ptr::null_mut()), 0);
            assert_eq!(ffxu_arena_seed_for_self_check(ptr::null_mut(), 1), 0);
        }
    }
}
