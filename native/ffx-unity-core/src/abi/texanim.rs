// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B19, room-animations): the C ABI of `crate::texanim`.
//
// Header block: native/include/ffx_unity_texanim.h.

//! The frame each of the map's texture animations shows.
use super::{Buf, with_game};
use crate::game::Game;

/// The newest update's texture animations of more than one frame
/// (`crate::texanim::read_into`'s encoding); 0 with an empty buffer when the
/// room has none.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_texture_animations(g: *mut Game, out: *mut Buf) -> i32 {
    unsafe {
        with_game(g, |g| {
            crate::texanim::copy_into(&mut g.held);
            // SAFETY: the caller passes a writable ffxu_buf or null.
            let Some(out) = out.as_mut() else {
                return 0;
            };
            *out = Buf::from_slice(&g.held);
            i32::from(!out.ptr.is_null())
        })
    }
}
