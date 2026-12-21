// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B400, completionist): the C ABI of `crate::completionist`.
//
// Header block: native/include/ffx_unity_completion.h.

use super::with_game;
use crate::completionist::{NavMap, NavMapCursor, Record};
use crate::game::Game;

/// Reads the save's completion bytes into `out` and returns 1 (valid) or 0 (no game / no save mapped; `out` holds
/// the invalid record then). Nothing is written to the game.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_completion_read(g: *mut Game, out: *mut Record) -> i32 {
    if out.is_null() {
        return 0;
    }
    unsafe {
        with_game(g, |g| {
            let rec = match g.shared().filter(|_| g.running()) {
                Some(shared) => {
                    let arena = shared.arena();
                    crate::completionist::read(arena)
                }
                None => Record::default(),
            };
            // SAFETY: the caller passes a writable ffxu_completion_record.
            out.write(rec);
            i32::from(rec.valid != 0)
        })
    }
}

/// Reads the NavMap's selected destination into `out` and returns 1 when `hi/hiku2100` runs and its variables were
/// read, else 0 (`out` holds the inactive selection then).
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_completion_navmap(g: *mut Game, out: *mut NavMap) -> i32 {
    if out.is_null() {
        return 0;
    }
    unsafe {
        with_game(g, |g| {
            let nav = match g.shared().filter(|_| g.running()) {
                Some(shared) => {
                    let arena = shared.arena();
                    crate::completionist::navmap(arena)
                }
                None => NavMap::default(),
            };
            // SAFETY: the caller passes a writable ffxu_completion_navmap.
            out.write(nav);
            i32::from(nav.active != 0)
        })
    }
}

/// Lane B587 (airship-game-menu-mouse): reads the NavMap event's cursor (`v7`) and last row (`v16`) into `out`
/// whatever its list holds (the game's own top menu has `v16 = 2` and no list) and returns 1 while active, else 0
/// (`out` holds the inactive cursor then). Nothing is written to the game.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_completion_navmap_cursor(g: *mut Game, out: *mut NavMapCursor) -> i32 {
    if out.is_null() {
        return 0;
    }
    unsafe {
        with_game(g, |g| {
            let cur = match g.shared().filter(|_| g.running()) {
                Some(shared) => crate::completionist::navmap_cursor(shared.arena()),
                None => NavMapCursor::default(),
            };
            // SAFETY: the caller passes a writable ffxu_completion_navmap_cursor.
            out.write(cur);
            i32::from(cur.active != 0)
        })
    }
}

/// Reads the NavMap's whole destination list (`v18[0..=v16]`, the list's order) into `out` (`cap` bytes) and returns
/// its row count, or 0 when the NavMap is not on its list, the list is longer than `cap` or any row is out of 1..=26
/// (`out` is untouched then). Lane B463b (airship-map-design).
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_completion_navmap_list(g: *mut Game, out: *mut u8, cap: i32) -> i32 {
    let Ok(cap) = usize::try_from(cap) else { return 0 };
    if out.is_null() || cap == 0 {
        return 0;
    }
    unsafe {
        with_game(g, |g| {
            let Some(shared) = g.shared().filter(|_| g.running()) else { return 0 };
            let mut ids = [0u8; crate::completionist::NAVMAP_LIST_MAX];
            let take = cap.min(ids.len());
            let n = crate::completionist::navmap_list(shared.arena(), &mut ids[..take]);
            // SAFETY: the caller passes `cap` writable bytes at `out`; n <= take <= cap.
            std::ptr::copy_nonoverlapping(ids.as_ptr(), out, n);
            i32::try_from(n).unwrap_or(0)
        })
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::ptr;

    #[test]
    fn abi_rejects_null_pointers() {
        unsafe {
            assert_eq!(ffxu_completion_read(ptr::null_mut(), ptr::null_mut()), 0);
            assert_eq!(ffxu_completion_navmap(ptr::null_mut(), ptr::null_mut()), 0);
            assert_eq!(ffxu_completion_navmap_cursor(ptr::null_mut(), ptr::null_mut()), 0);
            let mut cur = NavMapCursor { active: 9, row: 9, last_row: 9 };
            assert_eq!(ffxu_completion_navmap_cursor(ptr::null_mut(), &raw mut cur), 0, "no game");
            let mut ids = [7u8; 4];
            assert_eq!(ffxu_completion_navmap_list(ptr::null_mut(), ptr::null_mut(), 4), 0);
            assert_eq!(ffxu_completion_navmap_list(ptr::null_mut(), ids.as_mut_ptr(), 4), 0, "no game");
            assert_eq!(ffxu_completion_navmap_list(ptr::null_mut(), ids.as_mut_ptr(), 0), 0);
            assert_eq!(ffxu_completion_navmap_list(ptr::null_mut(), ids.as_mut_ptr(), -1), 0);
            assert_eq!(ids, [7u8; 4], "nothing written");
        }
    }
}
