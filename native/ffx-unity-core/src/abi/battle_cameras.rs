// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B52, battle-cameras): the C ABI of `crate::battle_cameras`.
//
// Header block: native/include/ffx_unity_battle_cameras.h.

//! The battle's idle cameras: the list, the game's own and FFXU's pick.
use super::with_game;
use crate::game::Game;

/// Copies the newest boundary's battle cameras ("FXBC", 80 bytes and 24 a shot) into `out` (`cap` bytes).
/// Returns the length, or 0 without a game or room, or when it does not fit. Asking is what keeps the module
/// reading at the game thread's boundaries.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_battle_cameras(g: *mut Game, out: *mut u8, cap: u32) -> i32 {
    if out.is_null() {
        return 0;
    }
    unsafe {
        with_game(g, |_| {
            let b = crate::battle_cameras::encoded();
            if b.len() > cap as usize {
                return 0;
            }
            // SAFETY: the caller passes at least `cap` writable bytes, and `b` fits.
            std::ptr::copy_nonoverlapping(b.as_ptr(), out, b.len());
            i32::try_from(b.len()).unwrap_or(0)
        })
    }
}

/// Asks for shot `shot` of the battle's list (0-based), or with a negative `shot` for the game's own (auto).
/// The game thread applies it at its next boundary, while somebody reads the wire form. Returns 1.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_battle_camera_pick(g: *mut Game, shot: i32) -> i32 {
    unsafe {
        with_game(g, |_| {
            crate::battle_cameras::ask(usize::try_from(shot).ok());
            1
        })
    }
}
