// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B512, battle-entry-effect): the C ABI of `crate::entry`.
//
// Header block: native/include/ffx_unity_screen.h.

//! The story battles' entry effect, as the game drew it.
use super::{Buf, with_game};
use crate::game::Game;

/// The entry effect as of `update` (negative: the newest) in
/// `crate::entry::Frame::encode_into`'s encoding; 0 with an empty buffer
/// before the first update.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_battle_entry(g: *mut Game, update: i64, out: *mut Buf) -> i32 {
    unsafe {
        with_game(g, |g| {
            crate::entry::copy_into(u32::try_from(update).ok(), &mut g.entry);
            // SAFETY: the caller passes a writable ffxu_buf or null.
            let Some(out) = out.as_mut() else {
                return 0;
            };
            *out = Buf::from_slice(&g.entry);
            i32::from(!out.ptr.is_null())
        })
    }
}
