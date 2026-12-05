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
