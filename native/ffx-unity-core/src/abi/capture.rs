// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B291, capture-helper): the C ABI of `crate::capture` (shared with lane B289, arena-ui).
//
// Header block: native/include/ffx_unity_core.h.

//! The arena's captures and list (area and species per fiend), the first three party members' Capture weapons and
//! each enemy's arena fiend. Read-only. Returns 1 and fills `out` and every non-null array (up to its cap) when the
//! game's arena list is mapped, else 0.

use super::with_game;
use crate::capture::{Header, MEMBERS, Snapshot};
use crate::game::Game;

/// Copies `src` into the caller's `dst` (`cap` elements), at most `src.len()`; returns the count copied.
///
/// # Safety
/// `dst` is null or points to `cap` writable elements.
unsafe fn copy_out<T: Copy>(src: &[T], dst: *mut T, cap: u32) -> usize {
    if dst.is_null() || cap == 0 {
        return 0;
    }
    let n = (cap as usize).min(src.len());
    // SAFETY: the caller provides `cap` writable elements.
    unsafe { std::ptr::copy_nonoverlapping(src.as_ptr(), dst, n) };
    n
}

#[unsafe(no_mangle)]
#[allow(clippy::too_many_arguments)]
pub unsafe extern "C" fn ffxu_capture_record(
    g: *mut Game,
    out: *mut Header,
    party: *mut u8,
    party_capture: *mut u8,
    captures: *mut u8,
    areas: *mut u8,
    species: *mut u16,
    rows_cap: u32,
    enemy_arena: *mut u16,
    enemies_cap: u32,
) -> u32 {
    if out.is_null() {
        return 0;
    }
    let snap = unsafe {
        with_game(g, |g| match g.shared() {
            Some(shared) => crate::capture::read(shared.arena()),
            None => Snapshot::default(),
        })
    };
    if snap.header.valid == 0 {
        return 0;
    }
    let mut header = snap.header;
    // SAFETY: each pointer is null or the caller's buffer of the stated length (3 for the party arrays).
    unsafe {
        #[allow(clippy::cast_possible_truncation)]
        copy_out(&snap.party, party, MEMBERS as u32);
        #[allow(clippy::cast_possible_truncation)]
        copy_out(&snap.party_capture, party_capture, MEMBERS as u32);
        let rows = copy_out(&snap.captures, captures, rows_cap)
            .max(copy_out(&snap.areas, areas, rows_cap))
            .max(copy_out(&snap.species, species, rows_cap));
        #[allow(clippy::cast_possible_truncation)] // at most LIST_ROWS (139)
        {
            header.rows = rows as u32;
        }
        copy_out(&snap.enemy_arena, enemy_arena, enemies_cap);
    }
    // SAFETY: caller provides a writable `ffxu_capture`.
    unsafe { out.write(header) };
    1
}
