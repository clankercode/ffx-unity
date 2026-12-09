// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B193, petrify-look): the C ABI of `crate::actor_hsv`.
//
// Header block: native/include/ffx_unity_actor_hsv.h.

//! Per-character HSV pass state and Petrify (stone) status.
use super::{Buf, with_game};
use crate::game::Game;

/// The active characters' HSV pass state and Petrify (stone) status as of
/// `update` (the snapshot the caller draws; negative: the newest), in
/// `crate::actor_hsv::encode_into`'s encoding; 0 with an empty buffer when
/// none was recorded for that update.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_actor_hsv(g: *mut Game, update: i64, out: *mut Buf) -> i32 {
    unsafe {
        with_game(g, |g| {
            crate::actor_hsv::copy_into(u32::try_from(update).ok(), &mut g.actor_hsv);
            // SAFETY: the caller passes a writable ffxu_buf or null.
            let Some(out) = out.as_mut() else {
                return 0;
            };
            *out = Buf::from_slice(&g.actor_hsv);
            i32::from(!out.ptr.is_null())
        })
    }
}
