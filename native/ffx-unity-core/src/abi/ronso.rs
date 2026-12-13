// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B270, ronso-hint): the C ABI of `crate::ronso`.
//
// Header block: native/include/ffx_unity_core.h.

//! Kimahri's Ronso Rage state (`joined`, `in_battle`, learnt command IDs) and per-enemy Lancet
//! commands (`actor + 0xf88 -> +6`). Read-only. Returns 1 and fills `out` (and any non-null output
//! arrays) when the game's kernel/save tables are loaded, else 0.

use super::with_game;
use crate::game::Game;

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_ronso_record(
    g: *mut Game,
    out: *mut crate::ronso::Header,
    rages: *mut u16,
    rages_cap: u32,
    enemy_rages: *mut u16,
    enemies_cap: u32,
) -> u32 {
    if out.is_null() {
        return 0;
    }
    let snap = unsafe {
        with_game(g, |g| match g.shared() {
            Some(shared) => crate::ronso::read(shared.arena()),
            None => crate::ronso::Snapshot::default(),
        })
    };
    if snap.header.valid == 0 {
        return 0;
    }
    let mut header = snap.header;
    if !rages.is_null() && rages_cap > 0 {
        let n = (header.rage_count as usize)
            .min(rages_cap as usize)
            .min(snap.rages.len());
        // SAFETY: caller provides a writable buffer of at least `rages_cap` u16s.
        unsafe {
            std::ptr::copy_nonoverlapping(snap.rages.as_ptr(), rages, n);
        }
        #[allow(clippy::cast_possible_truncation)]
        {
            header.rage_count = n as u32;
        }
    } else {
        header.rage_count = 0;
    }
    if !enemy_rages.is_null() && enemies_cap > 0 {
        let n = (enemies_cap as usize).min(snap.enemy_rages.len());
        // SAFETY: caller provides a writable buffer of at least `enemies_cap` u16s.
        unsafe {
            std::ptr::copy_nonoverlapping(snap.enemy_rages.as_ptr(), enemy_rages, n);
        }
    }
    // SAFETY: caller provides a writable `ffxu_ronso`.
    unsafe { out.write(header) };
    1
}
