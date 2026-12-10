// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B164, water-edges; lane B214, maplayers-cost): the C ABI of `crate::layer_state`.
//
// Header block: native/include/ffx_unity_classic.h.

//! Per-layer runtime alpha, offset/scale transform, and UI prerender flags for 2D map layers.
use super::{Buf, with_game};
use crate::game::Game;

/// Runtime state of the loaded 2D map layers as of `update` (negative: newest),
/// in `crate::layer_state::read_into`'s encoding, then LE32 the change counter as of the
/// read (lane B214). 1 whenever the buffer holds anything (the counter alone when no 2D
/// layers are loaded), else 0 with an empty buffer.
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

/// Lane B214: how often the 2D layer states changed since the game started (the observer's counter), and
/// the request for the observer to keep reading. A frontend showing 2D layers asks for this once a game
/// update and calls [`ffxu_layer_states`] only after the number moved from the one its last buffer
/// ended with; 0 without a game.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_layer_states_version(g: *mut Game) -> u32 {
    unsafe {
        with_game(g, |_| {
            crate::layer_state::watch();
            crate::layer_state::version()
        })
    }
}
