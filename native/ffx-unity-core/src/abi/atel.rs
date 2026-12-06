// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B68, atel-view): C ABI for Atel script disassembly and live VM workers.
//
// Header block: native/include/ffx_unity_atel.h.

//! Read-only Atel script disassembly and live worker sampling.

use std::ffi::c_char;
use std::panic::{AssertUnwindSafe, catch_unwind};

use super::{Buf, string, with_game, write_error, write_text};
use crate::game::Game;

/// Annotated disassembly of the current running script (`which` NULL or empty) or a named
/// map/monster/controller script, as UTF-8 JSON. Cached per script; dropped on room change.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_atel_disasm(
    g: *mut Game,
    which: *const c_char,
    buf: *mut c_char,
    cap: u32,
) -> i32 {
    catch_unwind(AssertUnwindSafe(|| {
        let which_str = if which.is_null() {
            ""
        } else {
            match unsafe { string(which) } {
                Ok(s) => s,
                Err(e) => return unsafe { write_error(buf, cap, e) },
            }
        };
        let shared = if g.is_null() {
            None
        } else {
            unsafe { with_game(g, |g| g.shared()) }
        };
        let json = crate::atel_view::disasm_for_game(shared.as_ref(), which_str);
        unsafe { write_text(buf, cap, &json) }
    }))
    .unwrap_or(-1)
}

/// Live state for every worker across active Atel controllers into a held `"ATLW"` binary buffer.
/// Returns 1 when non-empty data is written, 0 otherwise (`out` cleared).
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_atel_workers(g: *mut Game, out: *mut Buf) -> i32 {
    // SAFETY: the caller supplies a writable ffxu_buf or null.
    let Some(out_ref) = (unsafe { out.as_mut() }) else {
        return 0;
    };
    *out_ref = Buf::default();
    if g.is_null() {
        return 0;
    }
    unsafe {
        with_game(g, |g| {
            let Some(shared) = g.shared() else {
                return 0;
            };
            crate::atel_view::copy_workers_into(&shared, &mut g.atel_workers);
            *out_ref = Buf::from_slice(&g.atel_workers);
            i32::from(!out_ref.ptr.is_null())
        })
    }
}

// ---- Lane B73 (atel-breaks): watches & opcode 0x40 instruction breakpoints ----------------------

/// Arms a write watch on `storage0_offset` (`0x0a00` = story progress `g_SaveData + 0x0bec`),
/// byte width `1 | 2 | 4`, optional `target_value` (`< 0` = any change, `>= 0` = becomes N).
/// Returns 1 on success, 0 on error (message in `ffxu_last_error`).
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_atel_watch_set(
    g: *mut Game,
    storage0_offset: u32,
    width: u8,
    target_value: i32,
) -> i32 {
    if g.is_null() {
        return 0;
    }
    catch_unwind(AssertUnwindSafe(|| unsafe {
        with_game(g, |g| {
            let Some(shared) = g.shared() else {
                g.fail("game has not booted yet");
                return 0;
            };
            let target = (target_value >= 0).then(|| target_value.cast_unsigned());
            match crate::atel_breaks::set_watch(&shared, storage0_offset, width, target) {
                Ok(()) => 1,
                Err(e) => {
                    g.fail(&e);
                    0
                }
            }
        })
    }))
    .unwrap_or(0)
}

/// Disarms the active story-progress / storage-0 watch. Returns 1 on success.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_atel_watch_clear(g: *mut Game) -> i32 {
    let _ = g;
    catch_unwind(AssertUnwindSafe(|| {
        crate::atel_breaks::clear_watch();
        1
    }))
    .unwrap_or(0)
}

/// Sets an instruction breakpoint (opcode `0x40`, up to 4 per controller) at `(controller, code_offset)`.
/// Returns 1 on success, 0 on error (message in `ffxu_last_error`).
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_atel_bp_set(
    g: *mut Game,
    controller: u32,
    code_offset: u32,
) -> i32 {
    if g.is_null() {
        return 0;
    }
    catch_unwind(AssertUnwindSafe(|| unsafe {
        with_game(g, |g| {
            match crate::atel_breaks::set_breakpoint(g, controller, code_offset) {
                Ok(()) => 1,
                Err(e) => {
                    g.fail(&e);
                    0
                }
            }
        })
    }))
    .unwrap_or(0)
}

/// Clears one instruction breakpoint at `(controller, code_offset)` and restores its original byte.
/// Returns 1 if cleared, 0 otherwise.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_atel_bp_clear(
    g: *mut Game,
    controller: u32,
    code_offset: u32,
) -> i32 {
    if g.is_null() {
        return 0;
    }
    catch_unwind(AssertUnwindSafe(|| unsafe {
        with_game(g, |g| {
            i32::from(crate::atel_breaks::clear_breakpoint(g, controller, code_offset))
        })
    }))
    .unwrap_or(0)
}

/// Clears all instruction breakpoints across every controller and restores every written byte.
/// Returns the number of breakpoints cleared (or negative on panic).
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_atel_bp_clear_all(g: *mut Game) -> i32 {
    if g.is_null() {
        return 0;
    }
    catch_unwind(AssertUnwindSafe(|| unsafe {
        with_game(g, |g| {
            i32::try_from(crate::atel_breaks::clear_all_breakpoints(g)).unwrap_or(i32::MAX)
        })
    }))
    .unwrap_or(-1)
}

/// Fast zero-allocation poll token `(hit_seq << 32) | generation` so Unity only fetches
/// `ffxu_atel_breaks_state` JSON when a hit or breakpoint state change has occurred.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_atel_breaks_seq(g: *mut Game) -> u64 {
    let _ = g;
    crate::atel_breaks::packed_seq()
}

/// Current watch config, active breakpoints, and pending hit as UTF-8 JSON.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_atel_breaks_state(
    g: *mut Game,
    buf: *mut c_char,
    cap: u32,
) -> i32 {
    catch_unwind(AssertUnwindSafe(|| {
        let shared = if g.is_null() {
            None
        } else {
            unsafe { with_game(g, |g| g.shared()) }
        };
        let json = crate::atel_breaks::state_json(shared.as_ref());
        unsafe { write_text(buf, cap, &json) }
    }))
    .unwrap_or(-1)
}

/// Dismisses/acknowledges the pending hit banner matching `hit_seq`. Returns 1 if cleared, 0 otherwise.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_atel_break_ack(g: *mut Game, hit_seq: u64) -> i32 {
    let _ = g;
    catch_unwind(AssertUnwindSafe(|| i32::from(crate::atel_breaks::ack_hit(hit_seq)))).unwrap_or(0)
}

/// FNV-1a 64-bit checksum and byte length of `controller`'s active script block in live game memory
/// (used by tests to prove byte-exact restore after clearing breakpoints). Returns 1 on success, 0 otherwise.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_atel_block_checksum(
    g: *mut Game,
    controller: u32,
    out_hash: *mut u64,
    out_len: *mut u32,
) -> i32 {
    if g.is_null() || out_hash.is_null() || out_len.is_null() {
        return 0;
    }
    catch_unwind(AssertUnwindSafe(|| unsafe {
        with_game(g, |g| {
            let Some(shared) = g.shared() else {
                return 0;
            };
            let Some((hash, len)) = crate::atel_breaks::block_checksum(&shared, controller) else {
                return 0;
            };
            *out_hash = hash;
            *out_len = len;
            1
        })
    }))
    .unwrap_or(0)
}

// ---- Lane C2 (atel-vm): the record the C# Atel VM replays -----------------------------------------

/// Records `Script_Run` and `AtelDecodeSignal` from the next boot on (before `ffxu_start`; `--shadow`).
#[unsafe(no_mangle)]
pub extern "C" fn ffxu_enable_atel_shadow() {
    crate::atel_shadow::enable();
}

/// The Atel record of the update that ended at the boundary whose snapshot counts `update`
/// (`native/include/ffx_unity_atel.h`), held until the next call. 1 when kept, 0 otherwise (`out`
/// cleared; the record is off, or the update is older than the last eight).
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_atel_shadow_log(update: u32, out: *mut Buf) -> i32 {
    catch_unwind(AssertUnwindSafe(|| {
        // SAFETY: the caller supplies a writable ffxu_buf or null.
        let Some(out_ref) = (unsafe { out.as_mut() }) else {
            return 0;
        };
        *out_ref = Buf::default();
        let found = crate::atel_shadow::copy_log(update, |log| {
            *out_ref = Buf::from_slice(log);
        });
        i32::from(found)
    }))
    .unwrap_or(0)
}
