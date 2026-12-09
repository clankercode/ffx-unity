// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B164, water-edges): the C ABI of `crate::layer_state`.
//
// Header block: native/include/ffx_unity_classic.h.

//! Per-layer runtime alpha, offset/scale transform, and UI prerender flags for 2D map layers.
use super::{Buf, with_game};
use crate::game::Game;

/// Runtime state of the loaded 2D map layers as of `update` (negative: newest),
/// in `crate::layer_state::read_into`'s encoding; 0 with an empty buffer when
/// no 2D layers are loaded.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_layer_states(g: *mut Game, update: i64, out: *mut Buf) -> i32 {
    unsafe {
        with_game(g, |g| {
            let shared = g.shared();
            let newest = u32::try_from(crate::snapshots::global().update()).unwrap_or(0);
            let update = u32::try_from(update).ok();
            crate::layer_state::copy_into(update, shared.as_deref(), newest, &mut g.layer_state);
            let Some(out) = out.as_mut() else {
                return 0;
            };
            *out = Buf::from_slice(&g.layer_state);
            i32::from(!out.ptr.is_null())
        })
    }
}
