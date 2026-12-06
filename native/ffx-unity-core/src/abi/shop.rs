// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B102, shop): the C ABI of `crate::shop`.
//
// Header block: native/include/ffx_unity_shop.h.

use super::{Buf, with_game};
use crate::game::Game;

/// Copies the newest update's shop state record ("FXSH", version 1) into a
/// held buffer on `g` and returns 1 when a shop is open, or 0 without a game
/// or while no shop is open (`*out` is cleared).
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_shop_state(g: *mut Game, out: *mut Buf) -> i32 {
    // SAFETY: the caller supplies a writable result pointer, or null.
    let Some(out) = (unsafe { out.as_mut() }) else {
        return 0;
    };
    *out = Buf::default();
    unsafe {
        with_game(g, |g| {
            if !crate::shop::is_open() {
                g.shop.clear();
                return 0;
            }
            let state = crate::shop::state();
            if (state.flags & crate::shop::FLAG_OPEN) == 0 {
                g.shop.clear();
                return 0;
            }
            g.shop = crate::shop::encode(&state);
            *out = Buf::from_slice(&g.shop);
            i32::from(!out.ptr.is_null())
        })
    }
}
