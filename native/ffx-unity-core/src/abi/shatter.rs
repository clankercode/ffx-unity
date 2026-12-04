// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B23, screen-passes): the C ABI of `crate::shatter`.
//
// Header block: native/include/ffx_unity_screen.h.

//! The battle-entry transition's pieces, as the game drew them.
use super::{Buf, with_game};
use crate::game::Game;

/// The battle-entry transition as of `update` (negative: the newest) in
/// `crate::shatter::Frame::encode_into`'s encoding; 0 with an empty buffer
/// before the first update.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_battle_shatter(g: *mut Game, update: i64, out: *mut Buf) -> i32 {
    unsafe {
        with_game(g, |g| {
            crate::shatter::copy_into(u32::try_from(update).ok(), &mut g.shatter);
            // SAFETY: the caller passes a writable ffxu_buf or null.
            let Some(out) = out.as_mut() else {
                return 0;
            };
            *out = Buf::from_slice(&g.shatter);
            i32::from(!out.ptr.is_null())
        })
    }
}
