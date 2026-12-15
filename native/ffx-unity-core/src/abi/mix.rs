// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B421, mix-tracker): C ABI for Rikku's Mix table, event stream, and item inventory.
//
// Header block: native/include/ffx_unity_mix.h.

use super::{Buf, with_game};
use crate::game::Game;

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_mix_table(g: *mut Game, out: *mut Buf) -> i32 {
    if out.is_null() {
        return 0;
    }
    unsafe {
        with_game(g, |g| {
            if !crate::mix::encode_table(&mut g.mix_table) {
                *out = Buf::default();
                return 0;
            }
            *out = Buf::from_slice(&g.mix_table);
            1
        })
    }
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_mix_event_seq(_g: *mut Game) -> u32 {
    crate::mix::latest_event_seq()
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_mix_events(g: *mut Game, since_seq: u32, out: *mut Buf) -> i32 {
    if out.is_null() {
        return 0;
    }
    unsafe {
        with_game(g, |g| {
            let count = crate::mix::encode_events(since_seq, &mut g.mix_events);
            *out = if count > 0 {
                Buf::from_slice(&g.mix_events)
            } else {
                Buf::default()
            };
            count
        })
    }
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_mix_inventory(
    g: *mut Game,
    last_hash: u64,
    out_hash: *mut u64,
    out: *mut Buf,
) -> i32 {
    if out.is_null() || out_hash.is_null() {
        return -1;
    }
    unsafe {
        with_game(g, |g| {
            let Some(shared) = g.shared() else {
                *out = Buf::default();
                return -1;
            };
            match crate::mix::encode_inventory_if_changed(shared.arena(), last_hash, &mut g.mix_inventory) {
                Ok(Some(hash)) => {
                    *out_hash = hash;
                    *out = Buf::from_slice(&g.mix_inventory);
                    1
                }
                Ok(None) => {
                    *out_hash = last_hash;
                    *out = Buf::default();
                    0
                }
                Err(()) => {
                    *out = Buf::default();
                    -1
                }
            }
        })
    }
}
