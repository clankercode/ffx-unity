// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B400, completionist): the C ABI of `crate::completionist`.
//
// Header block: native/include/ffx_unity_completion.h.

use super::with_game;
use crate::completionist::{NavMap, Record};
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

#[cfg(test)]
mod tests {
    use super::*;
    use std::ptr;

    #[test]
    fn abi_rejects_null_pointers() {
        unsafe {
            assert_eq!(ffxu_completion_read(ptr::null_mut(), ptr::null_mut()), 0);
            assert_eq!(ffxu_completion_navmap(ptr::null_mut(), ptr::null_mut()), 0);
        }
    }
}
