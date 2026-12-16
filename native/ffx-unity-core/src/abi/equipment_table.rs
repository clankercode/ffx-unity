// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B449, auto-sale-marks): the C ABI of `crate::equipment_table`.
//
// Header block: native/include/ffx_unity_equipment.h.

use std::ptr;

use super::with_game;
use crate::equipment_table::{BYTES, RECORD};
use crate::game::Game;

/// Switches the `g_Equipment` watch on (`on` = 1) or off (0) and returns whether it was on. Without a
/// game it changes nothing and returns 0.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_equipment_watch(g: *mut Game, on: i32) -> i32 {
    unsafe { with_game(g, |_| i32::from(crate::equipment_table::set_wanted(on != 0))) }
}

/// Writes the kept table's generation and the update that wrote it; both 0 without a game or while
/// nothing is kept. Returns 1 while a table is kept, else 0.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_equipment_stamp(
    g: *mut Game,
    out_generation: *mut u32,
    out_update: *mut u32,
) -> i32 {
    let (generation, update) = unsafe { with_game(g, |_| crate::equipment_table::generation()) };
    // SAFETY: the caller supplies writable result pointers, or null.
    unsafe {
        if let Some(p) = out_generation.as_mut() {
            *p = generation;
        }
        if let Some(p) = out_update.as_mut() {
            *p = update;
        }
    }
    i32::from(generation != 0)
}

/// Copies the kept table (4,400 bytes) into `out` with its generation and update. Returns the bytes
/// copied, 0 without a game or while nothing is kept, -1 for a null buffer or a `cap` below 4,400.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_equipment_table(
    g: *mut Game,
    out: *mut u8,
    cap: u32,
    out_generation: *mut u32,
    out_update: *mut u32,
) -> i32 {
    if out.is_null() || (cap as usize) < BYTES {
        return -1;
    }
    let mut bytes = [0u8; BYTES];
    let kept = unsafe { with_game(g, |_| crate::equipment_table::copy_into(&mut bytes)) };
    let Some((generation, update)) = kept else {
        return 0;
    };
    // SAFETY: the caller passes at least `cap` writable bytes, and `cap` is at least `BYTES`.
    // The result pointers are the caller's, or null.
    unsafe {
        ptr::copy_nonoverlapping(bytes.as_ptr(), out, BYTES);
        if let Some(p) = out_generation.as_mut() {
            *p = generation;
        }
        if let Some(p) = out_update.as_mut() {
            *p = update;
        }
    }
    i32::try_from(BYTES).unwrap_or(0)
}

/// The 22-byte `g_Equipment` record of `slot` (0..199) read now into `out`. Returns 1 when the slot holds gear,
/// 0 without a game, for a free slot or one out of range, -1 for a null buffer.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_equipment_record(g: *mut Game, slot: u32, out: *mut u8) -> i32 {
    if out.is_null() {
        return -1;
    }
    let mut record = [0u8; RECORD];
    let held = unsafe {
        with_game(g, |g| {
            g.shared()
                .is_some_and(|s| crate::equipment_table::read_record(&s, slot, &mut record))
        })
    };
    if !held {
        return 0;
    }
    // SAFETY: the caller passes the 22 bytes of a record.
    unsafe { ptr::copy_nonoverlapping(record.as_ptr(), out, RECORD) };
    1
}
