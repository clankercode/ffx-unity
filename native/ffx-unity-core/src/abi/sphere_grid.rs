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

/// Copies the newest update's extended sphere grid board record ("FXSB",
/// 24576 bytes) into `out` (`cap` bytes at least 24576). Returns 24576, or
/// 0 without a game or room.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_sphere_grid_board(g: *mut Game, out: *mut u8, cap: u32) -> i32 {
    if out.is_null() || (cap as usize) < crate::sphere_grid::BOARD_BYTES {
        return 0;
    }
    unsafe {
        with_game(g, |_| {
            crate::sphere_grid::with_newest_board_encoded(|b| {
                // SAFETY: the caller passes at least `cap` writable bytes.
                std::ptr::copy_nonoverlapping(b.as_ptr(), out, b.len());
            });
            i32::try_from(crate::sphere_grid::BOARD_BYTES).unwrap_or(0)
        })
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn board_abi_rejects_null_game_null_buffer_and_short_cap() {
        let mut buf = vec![0u8; crate::sphere_grid::BOARD_BYTES];
        // SAFETY: null game handle, null out buffer, and short cap are guarded by the C ABI.
        unsafe {
            assert_eq!(
                ffxu_sphere_grid_board(std::ptr::null_mut(), buf.as_mut_ptr(), buf.len() as u32),
                0
            );
            assert_eq!(
                ffxu_sphere_grid_board(
                    std::ptr::null_mut(),
                    std::ptr::null_mut(),
                    crate::sphere_grid::BOARD_BYTES as u32
                ),
                0
            );
            assert_eq!(
                ffxu_sphere_grid_board(
                    std::ptr::null_mut(),
                    buf.as_mut_ptr(),
                    (crate::sphere_grid::BOARD_BYTES - 1) as u32
                ),
                0
            );
        }
    }
}