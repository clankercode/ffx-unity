// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B22, baaj-models): the C ABI of `crate::parts`.
//
// Header block: native/include/ffx_unity_parts.h.

//! The parts (models) of each character the game hides.
use super::{Buf, with_game};
use crate::game::Game;

/// The characters with a hidden part as of `update` (the snapshot the caller
/// draws; negative: the newest), in `crate::parts::read_into`'s encoding; 0
/// with an empty buffer when none has one.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_hidden_parts(g: *mut Game, update: i64, out: *mut Buf) -> i32 {
    unsafe {
        with_game(g, |g| {
            // its own buffer: the calls that share `held` replace it each frame
            crate::parts::copy_into(u32::try_from(update).ok(), &mut g.parts);
            // SAFETY: the caller passes a writable ffxu_buf or null.
            let Some(out) = out.as_mut() else {
                return 0;
            };
            *out = Buf::from_slice(&g.parts);
            i32::from(!out.ptr.is_null())
        })
    }
}
