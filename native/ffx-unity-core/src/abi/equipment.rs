// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B153, equipment-page): the C ABI of `crate::equipment`.
//
// Header block: native/include/ffx_unity_equipment.h.

use super::{Buf, with_game};
use crate::game::Game;

/// Copies the newest update's Equipment state record ("FXEQ", version 1) into a
/// held buffer on `g` and returns 1 while Equipment is open, or 0 without a game
/// or while Equipment is closed (`*out` is cleared).
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_equipment_state(g: *mut Game, out: *mut Buf) -> i32 {
    // SAFETY: the caller supplies a writable result pointer, or null.
    let Some(out) = (unsafe { out.as_mut() }) else {
        return 0;
    };
    *out = Buf::default();
    unsafe {
        with_game(g, |g| {
            if !crate::equipment::is_open() {
                g.equipment.clear();
                return 0;
            }
            let state = crate::equipment::state();
            if (state.flags & crate::equipment::FLAG_OPEN) == 0 {
                g.equipment.clear();
                return 0;
            }
            g.equipment = crate::equipment::encode(&state);
            *out = Buf::from_slice(&g.equipment);
            i32::from(!out.ptr.is_null())
        })
    }
}
