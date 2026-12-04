// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B23, screen-passes): the C ABI of `crate::dream`.
//
// Header block: native/include/ffx_unity_screen.h.

//! The flashback filter's quads, as the game drew them.
use super::{Buf, with_game};
use crate::game::Game;

/// The dream filter as of `update` (the snapshot the caller draws; negative:
/// the newest) in `crate::dream::Frame::encode_into`'s encoding; 0 with an
/// empty buffer before the first update.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_dream_filter(g: *mut Game, update: i64, out: *mut Buf) -> i32 {
    unsafe {
        with_game(g, |g| {
            crate::dream::copy_into(u32::try_from(update).ok(), &mut g.dream);
            // SAFETY: the caller passes a writable ffxu_buf or null.
            let Some(out) = out.as_mut() else {
                return 0;
            };
            *out = Buf::from_slice(&g.dream);
            i32::from(!out.ptr.is_null())
        })
    }
}
