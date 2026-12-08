// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B151, items-page): the C ABI of `crate::items`.
//
// Header block: native/include/ffx_unity_items.h.

use super::{Buf, with_game};
use crate::game::Game;

/// Copies the newest update's Items page state record ("FXIT", version 1) into
/// a held buffer on `g` and returns 1 while Items is open, or 0 without a game
/// or while Items is closed (`*out` is cleared).
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_items_state(g: *mut Game, out: *mut Buf) -> i32 {
    // SAFETY: the caller supplies a writable result pointer, or null.
    let Some(out) = (unsafe { out.as_mut() }) else {
        return 0;
    };
    *out = Buf::default();
    unsafe {
        with_game(g, |g| {
            if !crate::items::is_open() {
                g.items.clear();
                return 0;
            }
            let state = crate::items::state();
            if (state.flags & crate::items::FLAG_OPEN) == 0 {
                g.items.clear();
                return 0;
            }
            g.items = crate::items::encode(&state);
            *out = Buf::from_slice(&g.items);
            i32::from(!out.ptr.is_null())
        })
    }
}
