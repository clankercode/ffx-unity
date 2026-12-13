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

/// Lane B291: Capture on the equipped weapons of the `len` characters in `chrs` (save indices), for the
/// capture-helper self-check only (`--selftest-capture-helper`; refused otherwise). Queued for the next update, so
/// it is in place for a battle requested after it; the lines come back in the request results.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_selfcheck_give_capture(g: *mut Game, chrs: *const u8, len: u32) -> i32 {
    unsafe {
        with_game(g, |g| {
            if chrs.is_null() || len == 0 || len > 8 {
                return i32::from(g.fail("expected one to eight characters"));
            }
            let list = std::slice::from_raw_parts(chrs, len as usize).iter().map(|&c| u32::from(c)).collect();
            i32::from(g.give_capture_for_self_check(list))
        })
    }
}
