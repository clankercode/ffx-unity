// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B32, sphere-grid): the C ABI of `crate::sphere_grid`.
//
// Header block: native/include/ffx_unity_sphere_grid.h.

//! The sphere grid's zoom, open list panel and help line of the newest update.
use super::with_game;
use crate::game::Game;

/// Copies the newest update's sphere grid panel record ("FXSG", 4096 bytes)
/// into `out` (`cap` bytes at least 4096). Returns 4096, or 0 without a game
/// or room.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_sphere_grid_panel(g: *mut Game, out: *mut u8, cap: u32) -> i32 {
    if out.is_null() || (cap as usize) < crate::sphere_grid::BYTES {
        return 0;
    }
    unsafe {
        with_game(g, |_| {
            let b = crate::sphere_grid::encode(&crate::sphere_grid::window());
            // SAFETY: the caller passes at least `cap` writable bytes.
            std::ptr::copy_nonoverlapping(b.as_ptr(), out, b.len());
            i32::try_from(b.len()).unwrap_or(0)
        })
    }
}